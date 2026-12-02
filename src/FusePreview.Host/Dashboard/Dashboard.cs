using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// A page on this machine (http://127.0.0.1:<port>/) that charts what each connected app
	// sends while it is open (AppMetrics: memory, frame rate, slow frames, elements), with what
	// the preview printed: reloads, rebuilds and errors as marks on the charts, and the log.
	// The apps measure only while someone looks: the first request turns the metrics on, and
	// they go off a while after the last.
	public sealed class Dashboard : IDisposable
	{
		// Enough for a quarter of an hour at one sample a second.
		const int KeptSamples = 900;
		const int KeptEvents = 300;
		static readonly TimeSpan Idle = TimeSpan.FromSeconds(10);

		readonly TcpListener _listener;
		readonly Func<bool, int> _setMetrics;
		readonly Stopwatch _clock = Stopwatch.StartNew();
		readonly object _lock = new object();
		readonly Dictionary<object, App> _apps = new Dictionary<object, App>();
		readonly Queue<Event> _events = new Queue<Event>();
		readonly Timer _idleCheck;
		DateTime _lastRequest = DateTime.MinValue;
		bool _metricsOn;
		int _lastAppId;
		volatile bool _running = true;

		public string Url { get; }

		sealed class App
		{
			public int Id;
			public string Device = "";
			public bool Connected = true;
			public readonly Queue<double[]> Samples = new Queue<double[]>();
		}

		readonly struct Event
		{
			public readonly double Time;
			public readonly string Kind, Text;

			public Event(double time, string kind, string text)
			{
				Time = time;
				Kind = kind;
				Text = text;
			}
		}

		// setMetrics turns the metrics on or off in every app, and returns how many there are.
		public Dashboard(int port, Func<bool, int> setMetrics)
		{
			_setMetrics = setMetrics;
			_listener = Listen(port);
			Url = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "/";
			new Thread(AcceptLoop) { IsBackground = true, Name = "fuse-preview dashboard" }.Start();
			_idleCheck = new Timer(_ => StopMetricsWhenIdle(), null, Idle, Idle);
			PreviewLog.Printed += OnPrinted;
		}

		// The port asked for, or any free one if that is taken.
		static TcpListener Listen(int port)
		{
			try
			{
				var listener = new TcpListener(IPAddress.Loopback, port);
				listener.Start();
				return listener;
			}
			catch (SocketException)
			{
				var listener = new TcpListener(IPAddress.Loopback, 0);
				listener.Start();
				return listener;
			}
		}

		double Now => _clock.Elapsed.TotalSeconds;

		public void Add(object session, AppMetrics metrics)
		{
			lock (_lock)
			{
				if (!_apps.TryGetValue(session, out var app))
				{
					_apps[session] = app = new App { Id = ++_lastAppId };
					AddEvent("connect", (metrics.Device.Length > 0 ? metrics.Device : "An app") + " connected");
				}
				app.Device = metrics.Device;
				app.Samples.Enqueue(new[] { Now, metrics.Memory, metrics.Fps, metrics.Longest, metrics.Slow, metrics.Elements });
				while (app.Samples.Count > KeptSamples)
					app.Samples.Dequeue();
			}
		}

		public void Disconnected(object session)
		{
			lock (_lock)
			{
				if (_apps.TryGetValue(session, out var app) && app.Connected)
				{
					app.Connected = false;
					AddEvent("connect", (app.Device.Length > 0 ? app.Device : "An app") + " disconnected");
				}
			}
		}

		// What the preview printed that shows on the charts.
		void OnPrinted(string line, bool error)
		{
			var kind =
				line.StartsWith("Preview updated") ? "reload" :
				line.StartsWith("Rebuilding") ? "rebuild" :
				line.StartsWith("The UX did not compile") ? "error" :
				error && line.StartsWith("App: ") ? "error" :
				null;
			if (kind != null)
				lock (_lock)
					AddEvent(kind, line.Split('\n')[0]);
		}

		void AddEvent(string kind, string text)
		{
			_events.Enqueue(new Event(Now, kind, text));
			while (_events.Count > KeptEvents)
				_events.Dequeue();
		}

		// {"now","apps":[{"id","device","connected","samples":[[t,memory,fps,longest,slow,elements]...]}],
		// "events":[[t,kind,text]...],"log":{"next","lines"}}: what came after since (seconds), and
		// the log from line log on.
		internal string Data(double since, long log)
		{
			StartMetrics();
			var (lines, next) = PreviewLog.Since(log);
			lock (_lock)
				return JsonSerializer.Serialize(new
				{
					now = Now,
					apps = _apps.Values.Select(a => new
					{
						id = a.Id,
						device = a.Device,
						connected = a.Connected,
						samples = a.Samples.Where(s => s[0] > since).Select(s => s.Select(Round)),
					}),
					events = _events.Where(e => e.Time > since).Select(e => new object[] { Round(e.Time), e.Kind, e.Text }),
					log = new { next, lines },
				});
		}

		static double Round(double value) => Math.Round(value, 2);

		void StartMetrics()
		{
			lock (_lock)
			{
				_lastRequest = DateTime.UtcNow;
				if (_metricsOn)
					return;
				_metricsOn = true;
			}
			_setMetrics(true);
		}

		void StopMetricsWhenIdle()
		{
			lock (_lock)
			{
				if (!_metricsOn || DateTime.UtcNow - _lastRequest < Idle)
					return;
				_metricsOn = false;
			}
			_setMetrics(false);
		}

		void AcceptLoop()
		{
			while (_running)
			{
				TcpClient client;
				try
				{
					client = _listener.AcceptTcpClient();
				}
				catch (Exception e) when (e is SocketException || e is ObjectDisposedException || e is InvalidOperationException)
				{
					return;
				}
				new Thread(() => Serve(client)) { IsBackground = true }.Start();
			}
		}

		// One GET a connection: the page, or its data.
		void Serve(TcpClient client)
		{
			using (client)
			{
				try
				{
					var stream = client.GetStream();
					var reader = new StreamReader(stream, Encoding.ASCII);
					var request = reader.ReadLine() ?? "";
					// The headers, read so closing does not reset the connection before the answer.
					while (!string.IsNullOrEmpty(reader.ReadLine())) { }
					var parts = request.Split(' ');
					var target = parts.Length > 1 ? parts[1] : "/";
					var path = target.Split('?')[0];
					var query = Query(target);

					if (parts[0] != "GET")
						Respond(stream, "405 Method Not Allowed", "text/plain", "GET only");
					else if (path == "/")
						Respond(stream, "200 OK", "text/html; charset=utf-8", Page.Value);
					else if (path == "/data")
						Respond(stream, "200 OK", "application/json",
							Data(Number(query, "since", -1), (long)Number(query, "log", 0)));
					else
						Respond(stream, "404 Not Found", "text/plain", "Not found");
				}
				catch (IOException) { }
				catch (SocketException) { }
			}
		}

		static Dictionary<string, string> Query(string target)
		{
			var query = new Dictionary<string, string>();
			var at = target.IndexOf('?');
			if (at < 0)
				return query;
			foreach (var pair in target.Substring(at + 1).Split('&'))
			{
				var equals = pair.IndexOf('=');
				if (equals > 0)
					query[pair.Substring(0, equals)] = Uri.UnescapeDataString(pair.Substring(equals + 1));
			}
			return query;
		}

		static double Number(Dictionary<string, string> query, string name, double otherwise) =>
			query.TryGetValue(name, out var text) && double.TryParse(text, System.Globalization.NumberStyles.Float,
				System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : otherwise;

		static void Respond(Stream stream, string status, string type, string body)
		{
			var content = Encoding.UTF8.GetBytes(body);
			var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type
				+ "\r\nContent-Length: " + content.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
			stream.Write(head, 0, head.Length);
			stream.Write(content, 0, content.Length);
		}

		static readonly Lazy<string> Page = new Lazy<string>(() =>
		{
			using (var page = typeof(Dashboard).Assembly.GetManifestResourceStream("Fuse.Preview.Dashboard.html"))
			using (var reader = new StreamReader(page))
				return reader.ReadToEnd();
		});

		// Opens the page in the browser.
		public void Open()
		{
			try
			{
				Process.Start(new ProcessStartInfo(Url) { UseShellExecute = true });
			}
			catch (Exception e) when (e is System.ComponentModel.Win32Exception || e is InvalidOperationException)
			{
				PreviewLog.Error("Could not open a browser: " + e.Message + ". Open " + Url + " yourself.");
			}
		}

		public void Dispose()
		{
			_running = false;
			PreviewLog.Printed -= OnPrinted;
			_idleCheck.Dispose();
			_listener.Stop();
		}
	}
}
