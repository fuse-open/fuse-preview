using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using Outracks;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// What the dashboard asks of the preview (SimulatorServer).
	public interface IDashboardHost
	{
		// Turns the apps' metrics on or off; returns how many apps there are.
		int SetMetrics(bool on);
		// An app's answer to an AppQuery, or why there is none.
		(bool Succeeded, string Text) Ask(object app, string kind, string argument);
		bool DesignMode { get; }
		int SetDesignMode(bool on);
		// Outlines in the apps, in design mode, what a UX line made (file relative to the project).
		void Highlight(string file, int line);
		// Outlines in one app, in design mode, the element at a path of its tree alone; in an app
		// too old for that, what its UX line made.
		void Outline(object app, string path, string file, int line);
		// Shows a UX line in the editors.
		void Reveal(string file, int line);
		// Sets attributes (a null value removes one) of the element of type tag whose tag starts
		// on a UX line, in the file; null when it did, or why not.
		string SetAttributes(string file, int line, string tag, IReadOnlyList<(string Name, string Value)> changes);
	}

	// A page on this machine (http://127.0.0.1:<port>/) with views of the apps:
	// - Performance: what each connected app sends while the page is open (AppMetrics: memory,
	//   frame rate, slow frames, elements), with reloads, rebuilds and errors the preview printed
	//   as marks on the charts. The apps measure only while someone looks: the first request
	//   turns the metrics on, and they go off a while after the last.
	// - Elements: an app's element tree and one element's properties, as a browser's inspector;
	//   an element tapped in design mode is selected, and one selected is outlined in the apps.
	// - Network: the apps' HTTP requests and WebSockets while the page is open (AppNetwork).
	// - Log: what the preview printed.
	// Requests that change something are POSTs with an X-Fuse-Preview header, which a page from
	// elsewhere cannot send; and only requests addressed to this host are answered.
	public sealed class Dashboard : IDisposable
	{
		// Enough for a quarter of an hour at one sample a second.
		const int KeptSamples = 900;
		const int KeptEvents = 300;
		const int KeptRequests = 500;
		// Apps that disconnected, whose charts stay for a while.
		const int KeptGone = 8;
		// A WebSocket's latest messages; the counts cover all of them.
		const int KeptMessages = 200;
		static readonly TimeSpan Idle = TimeSpan.FromSeconds(10);
		// An agent asks for the requests now and then, so the apps keep reporting them for longer.
		static readonly TimeSpan AgentIdle = TimeSpan.FromMinutes(10);

		readonly TcpListener _listener;
		readonly IDashboardHost _host;
		readonly string _title;
		readonly JsonArray _missingHooks;
		readonly Stopwatch _clock = Stopwatch.StartNew();
		readonly object _lock = new object();
		readonly Dictionary<object, App> _apps = new Dictionary<object, App>();
		readonly List<App> _gone = new List<App>();
		readonly Queue<Event> _events = new Queue<Event>();
		readonly Timer _idleCheck;
		DateTime _lastRequest = DateTime.MinValue;
		bool _metricsOn;
		int _lastAppId;
		// The network requests, oldest first, each as the app reported it, with the app's id and
		// the number of the change that last touched it; cleared counts the clears.
		readonly List<JsonObject> _requests = new List<JsonObject>();
		int _requestChange;
		int _cleared;

		// The element last tapped in design mode: which app, and the UX line that made it.
		int _selection;
		int _selectedApp;
		string _selectedFile;
		int _selectedLine;
		string _selectedPath = "";
		volatile bool _running = true;

		public string Url { get; }

		sealed class App
		{
			public int Id;
			public string Device = "";
			public bool Connected = true;
			// Its connect event is shown once, at its first metrics.
			public bool Announced;
			public readonly Queue<double[]> Samples = new Queue<double[]>();
			public string Name => Device.Length > 0 ? Device : "An app";
		}

		readonly record struct Event(double Time, string Kind, string Text);

		// hooks: the LibraryHooks defines the apps are built with, so the Network tab can say what
		// it cannot show; null for all.
		public Dashboard(int port, IDashboardHost host, string title = null, IEnumerable<string> hooks = null)
		{
			_host = host;
			_title = title;
			_missingHooks = new JsonArray(LibraryHooks.All.Where(h => hooks != null && !hooks.Contains(h.Define))
				.Select(h => (JsonNode)new JsonObject { ["shows"] = h.Shows, ["needs"] = h.Needs }).ToArray());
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
				return Started(port);
			}
			catch (SocketException)
			{
				return Started(0);
			}
		}

		static TcpListener Started(int port)
		{
			var listener = new TcpListener(IPAddress.Loopback, port);
			listener.Start();
			return listener;
		}

		double Now => _clock.Elapsed.TotalSeconds;

		// What an app reports (AppMetrics, AppNetwork).
		public void Report(object session, IBinaryMessage message)
		{
			var metrics = message.TryParse(AppMetrics.MessageType, AppMetrics.ReadDataFrom);
			if (metrics.HasValue)
				Add(session, metrics.Value);
			var request = message.TryParse(AppNetwork.MessageType, AppNetwork.ReadDataFrom);
			if (request.HasValue)
				AddRequest(session, request.Value.Json);
		}

		// A request starting, or its end, merged into what came of it before.
		void AddRequest(object session, string json)
		{
			JsonObject report;
			try
			{
				report = JsonNode.Parse(json) as JsonObject;
			}
			catch (JsonException)
			{
				return;
			}
			var id = (string)report?["id"];
			if (id == null)
				return;

			lock (_lock)
			{
				var app = AppOf(session).Id;
				var request = _requests.FirstOrDefault(r => (int)r["app"] == app && (string)r["id"] == id);
				if (request == null)
				{
					request = new JsonObject { ["app"] = app };
					_requests.Add(request);
					if (_requests.Count > KeptRequests)
						_requests.RemoveAt(0);
				}
				foreach (var field in report.ToList())
					if (field.Key == "message" && field.Value is JsonObject message)
						AddMessage(request, message);
					else
						request[field.Key] = field.Value?.DeepClone();
				request["change"] = ++_requestChange;
			}
		}

		// A WebSocket's message, kept with its latest ones; "messages" counts them all and "size"
		// their bytes.
		static void AddMessage(JsonObject socket, JsonObject message)
		{
			if (socket["messageList"] is not JsonArray list)
				socket["messageList"] = list = new JsonArray();
			list.Add(message.DeepClone());
			if (list.Count > KeptMessages)
				list.RemoveAt(0);
			socket["messages"] = ((int?)socket["messages"] ?? 0) + 1;
			socket["size"] = ((long?)socket["size"] ?? 0) + ((long?)message["size"] ?? 0);
		}

		// {"cleared","change","missing":[{"shows","needs"}...],"reporting","requests":[...]}: the
		// requests changed after change since, unless they were cleared since (cleared differs),
		// then all. missing is what the apps' libraries cannot report, reporting how many can.
		internal string Requests(int since, int cleared)
		{
			lock (_lock)
			{
				var all = cleared != _cleared;
				return new JsonObject
				{
					["cleared"] = _cleared,
					["missing"] = _missingHooks.DeepClone(),
					["reporting"] = LibraryHooks.All.Length - _missingHooks.Count,
					["change"] = _requestChange,
					["requests"] = new JsonArray(_requests.Where(r => all || (int)r["change"] > since).Select(r => r.DeepClone()).ToArray()),
				}.ToJsonString();
			}
		}

		// AppQuery.Network, for agents ('fuse-preview mcp'): "since=<change>", the requests changed
		// after it, without headers and bodies, as {"change","missing","requests"}; or
		// "id=<app>/<id>", that request in full, or {"error"}.
		internal string Network(string argument)
		{
			StartMetrics(AgentIdle);
			lock (_lock)
			{
				if (argument.StartsWith("id="))
				{
					var id = argument.Substring(3);
					var request = _requests.FirstOrDefault(r => r["app"] + "/" + r["id"] == id);
					if (request == null)
						return JsonSerializer.Serialize(new { error = "No request " + id + " is kept; the dashboard keeps the last " + KeptRequests + "." });
					var full = request.DeepClone().AsObject();
					full.Remove("change");
					return full.ToJsonString();
				}

				int.TryParse(argument.StartsWith("since=") ? argument.Substring(6) : "", out var since);
				var brief = new[] { "app", "id", "kind", "method", "url", "status", "statusText", "failed", "closed", "duration", "size", "messages", "started" };
				return new JsonObject
				{
					["change"] = _requestChange,
					["missing"] = _missingHooks.DeepClone(),
					["requests"] = new JsonArray(_requests.Where(r => (int)r["change"] > since)
						.Select(r => (JsonNode)new JsonObject(brief.Where(f => r[f] != null).Select(f => KeyValuePair.Create(f, r[f].DeepClone()))))
						.ToArray()),
				}.ToJsonString();
			}
		}

		void ClearRequests()
		{
			lock (_lock)
			{
				_requests.Clear();
				_cleared++;
			}
		}

		public void Add(object session, AppMetrics metrics)
		{
			lock (_lock)
			{
				var app = AppOf(session);
				app.Device = metrics.Device ?? "";
				if (!app.Announced)
				{
					app.Announced = true;
					AddEvent("connect", app.Name + " connected");
				}
				app.Samples.Enqueue(new[] { Now, metrics.Memory, metrics.Fps, metrics.Longest, metrics.Slow, metrics.Elements });
				while (app.Samples.Count > KeptSamples)
					app.Samples.Dequeue();
			}
		}

		// An element tapped in design mode, which the Elements view selects: by its path when the
		// app sends one, as a line can make several (an Each's items, a page kept twice).
		public void Selected(object session, string file, int line, string path = "")
		{
			lock (_lock)
			{
				_selection++;
				_selectedApp = AppOf(session).Id;
				_selectedFile = file;
				_selectedLine = line;
				_selectedPath = path ?? "";
			}
		}

		App AppOf(object session)
		{
			if (!_apps.TryGetValue(session, out var app))
				_apps[session] = app = new App { Id = ++_lastAppId };
			return app;
		}

		object SessionOf(int id)
		{
			lock (_lock)
				return _apps.FirstOrDefault(a => a.Value.Id == id && a.Value.Connected).Key
					?? _apps.FirstOrDefault(a => a.Value.Connected).Key;
		}

		public void Disconnected(object session)
		{
			lock (_lock)
			{
				if (_apps.TryGetValue(session, out var app) && app.Connected)
				{
					app.Connected = false;
					AddEvent("connect", app.Name + " disconnected");
					_apps.Remove(session);
					_gone.Add(app);
					while (_gone.Count > KeptGone)
						_gone.RemoveAt(0);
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

		// {"title","now","design","selected":{"n","app","file","line","path"},"apps":[{"id","device","connected",
		// "samples":[[t,memory,fps,longest,slow,elements]...]}],"events":[[t,kind,text]...],
		// "log":{"next","lines"}}: what came after since (seconds), and the log from line log on.
		internal string Data(double since, long log)
		{
			StartMetrics();
			var (lines, next) = PreviewLog.Since(log);
			lock (_lock)
				return JsonSerializer.Serialize(new
				{
					title = _title,
					now = Now,
					design = _host.DesignMode,
					selected = _selection == 0 ? null : new { n = _selection, app = _selectedApp, file = _selectedFile, line = _selectedLine, path = _selectedPath },
					apps = _gone.Concat(_apps.Values).OrderBy(a => a.Id).Where(a => a.Device.Length > 0 || a.Samples.Count > 0).Select(a => new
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

		void StartMetrics(TimeSpan keep = default)
		{
			lock (_lock)
			{
				var last = DateTime.UtcNow + keep;
				if (last > _lastRequest)
					_lastRequest = last;
				if (_metricsOn)
					return;
				_metricsOn = true;
			}
			_host.SetMetrics(true);
		}

		void StopMetricsWhenIdle()
		{
			lock (_lock)
			{
				if (!_metricsOn || DateTime.UtcNow - _lastRequest < Idle)
					return;
				_metricsOn = false;
			}
			_host.SetMetrics(false);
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

		// One request a connection.
		void Serve(TcpClient client)
		{
			using (client)
			{
				try
				{
					var stream = client.GetStream();
					var reader = new StreamReader(stream, Encoding.ASCII);
					var request = (reader.ReadLine() ?? "").Split(' ');
					// The headers, read all so closing does not reset the connection before the answer.
					var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
					string header;
					while (!string.IsNullOrEmpty(header = reader.ReadLine()))
					{
						var colon = header.IndexOf(':');
						if (colon > 0)
							headers[header.Substring(0, colon).Trim()] = header.Substring(colon + 1).Trim();
					}

					var method = request[0];
					var target = request.Length > 1 ? request[1] : "/";
					var (status, type, body) = Answer(method, target.Split('?')[0], Query(target), headers);
					Respond(stream, status, type, body);
				}
				catch (IOException) { }
				catch (SocketException) { }
			}
		}

		const string Json = "application/json";
		static readonly (string, string, string) NoContent = ("204 No Content", "text/plain", "");
		static readonly (string, string, string) NotFound = ("404 Not Found", "text/plain", "Not found");

		// The status, content type and body of the answer to a request.
		(string, string, string) Answer(string method, string path, Dictionary<string, string> query, Dictionary<string, string> headers)
		{
			// A page elsewhere that made its name point here (DNS rebinding) sends its own name.
			var url = new Uri(Url);
			if (!headers.TryGetValue("Host", out var host) || (host != url.Authority && host != "localhost:" + url.Port))
				return ("421 Misdirected Request", "text/plain", "This dashboard answers " + Url + " only.");

			if (method == "POST")
			{
				if (!headers.ContainsKey("X-Fuse-Preview"))
					return ("403 Forbidden", "text/plain", "Changes come from the dashboard only.");
				switch (path)
				{
					case "/highlight":
						if (query.ContainsKey("path"))
							_host.Outline(SessionOf((int)Number(query, "app", 0)), Text(query, "path"), Text(query, "file"), (int)Number(query, "line", 0));
						else
							_host.Highlight(Text(query, "file"), (int)Number(query, "line", 0));
						return NoContent;
					case "/reveal":
						_host.Reveal(Text(query, "file"), (int)Number(query, "line", 0));
						return NoContent;
					case "/design":
						_host.SetDesignMode(Text(query, "on") == "true");
						return NoContent;
					case "/network/clear":
						ClearRequests();
						return NoContent;
					case "/save":
						return Save(query);
					case "/set":
						return AskApp(query, AppQuery.Set, Text(query, "target") + "\n" + Text(query, "name") + "\n" + Text(query, "value"));
				}
				return NotFound;
			}
			if (method != "GET")
				return ("405 Method Not Allowed", "text/plain", "GET or POST only");

			switch (path)
			{
				case "/data":
					return ("200 OK", Json, Data(Number(query, "since", -1), (long)Number(query, "log", 0)));
				case "/network":
					StartMetrics();
					return ("200 OK", Json, Requests((int)Number(query, "since", 0), (int)Number(query, "cleared", -1)));
				case "/tree":
					return AskApp(query, AppQuery.Tree, "");
				case "/inspect":
					return AskApp(query, AppQuery.Inspect, Text(query, "target"));
			}
			return Files.Value.TryGetValue(path == "/" ? "index.html" : path.Substring(1), out var file)
				? ("200 OK", file.Type, file.Text)
				: NotFound;
		}

		// Saves what was tried in the app to the element's UX file: file, line, tag (the element's
		// type, which picks it among the tags on its line), and changes, a JSON
		// list of [name, value], with null for a value to remove. {} when saved, or {"error"}.
		(string, string, string) Save(Dictionary<string, string> query)
		{
			List<(string, string)> changes;
			try
			{
				changes = JsonNode.Parse(Text(query, "changes")).AsArray()
					.Select(c => ((string)c[0], (string)c[1])).ToList();
			}
			catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is NullReferenceException)
			{
				return ("400 Bad Request", "text/plain", "changes is not a list of [name, value].");
			}
			var tag = Text(query, "tag");
			var error = _host.SetAttributes(Text(query, "file"), (int)Number(query, "line", 0), tag.Length > 0 ? tag : null, changes);
			return ("200 OK", Json, error == null ? "{}" : JsonSerializer.Serialize(new { error }));
		}

		// An app's answer as JSON, or {"error"} saying why there is none.
		(string, string, string) AskApp(Dictionary<string, string> query, string kind, string argument)
		{
			// An app the dashboard has not heard from yet is asked as the first one.
			var (succeeded, text) = _host.Ask(SessionOf((int)Number(query, "app", 0)), kind, argument);
			return ("200 OK", Json, succeeded ? text : JsonSerializer.Serialize(new { error = text }));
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

		static string Text(Dictionary<string, string> query, string name) =>
			query.TryGetValue(name, out var text) ? text : "";

		static double Number(Dictionary<string, string> query, string name, double otherwise) =>
			double.TryParse(Text(query, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : otherwise;

		static void Respond(Stream stream, string status, string type, string body)
		{
			var content = Encoding.UTF8.GetBytes(body);
			var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " + type
				+ "\r\nContent-Length: " + content.Length + "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n");
			stream.Write(head, 0, head.Length);
			stream.Write(content, 0, content.Length);
		}

		// The page's files (Page/: index.html, css/, js/), by their path under it.
		const string FilePrefix = "Fuse.Preview.Dashboard/";
		static readonly Lazy<Dictionary<string, (string Type, string Text)>> Files = new Lazy<Dictionary<string, (string, string)>>(() =>
		{
			var assembly = typeof(Dashboard).Assembly;
			var files = new Dictionary<string, (string, string)>();
			foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(FilePrefix)))
				using (var reader = new StreamReader(assembly.GetManifestResourceStream(name)))
				{
					var path = name.Substring(FilePrefix.Length).Replace('\\', '/');
					files[path] = (TypeOf(path), reader.ReadToEnd());
				}
			return files;
		});

		static string TypeOf(string path)
		{
			switch (Path.GetExtension(path))
			{
				case ".html": return "text/html; charset=utf-8";
				case ".css": return "text/css; charset=utf-8";
				case ".js": return "text/javascript; charset=utf-8";
				default: return "text/plain; charset=utf-8";
			}
		}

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
