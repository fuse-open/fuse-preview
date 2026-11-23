using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using Outracks;
using Outracks.Simulator;
using Outracks.Simulator.Protocol;
using Uno.ProjectFormat;

namespace Fuse.Preview
{
	// Accepts the preview client and speaks the simulator protocol: each message
	// is a type string, a byte count and the payload (BinaryMessage).
	public class SimulatorServer : IDisposable
	{
		readonly TcpListener _listener;
		readonly Action<string> _log;
		readonly string _projectPath;
		readonly string _unoVersion;
		readonly string _target;
		readonly Action<string> _onBuilt;
		bool _running = true;

		public SimulatorServer(int port, string projectPath, string unoVersion, string target,
			Action<string> onBuilt, Action<string> log)
		{
			_log = log;
			_projectPath = projectPath;
			_unoVersion = unoVersion;
			_target = target;
			_onBuilt = onBuilt;
			_listener = new TcpListener(IPAddress.Any, port);
			_listener.Start();

			new Thread(AcceptLoop) { IsBackground = true }.Start();
			_log("Simulator host listening on port " + port);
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
				catch (SocketException)
				{
					return;
				}
				catch (InvalidOperationException)
				{
					return;
				}

				new Thread(() => Serve(client)) { IsBackground = true }.Start();
			}
		}

		void Serve(TcpClient client)
		{
			using (client)
			using (var stream = client.GetStream())
			using (var reader = new BinaryReader(stream))
			using (var writer = new BinaryWriter(stream))
			{
				_log("Preview client connected from " + client.Client.RemoteEndPoint);
				BinaryMessage.WriteTo(new DebugLog("host", "host", "connected"), writer);
				writer.Flush();

				SendBytecode(writer);

				try
				{
					while (_running)
					{
						var message = BinaryMessage.ReadFrom(reader);
						_log("client message: " + message.Type);
					}
				}
				catch (EndOfStreamException) { }
				catch (IOException) { }
				catch (ObjectDisposedException) { }

				_log("Preview client disconnected");
			}
		}

		// Compiles the project's UX into bytecode, sends it, and recompiles whenever
		// a UX file changes.
		void SendBytecode(BinaryWriter writer)
		{
			FileSystemWatcher watcher = null;
			try
			{
				var builder = new Builder(new UnoBuild(_unoVersion, PreviewRunner.TargetFor(_target)));
				var reifier = new Reifier(builder);
				var requests = new Subject<GenerateBytecode>();

				// Reify answers RebuildRequired until a build is available, so the
				// request is only pushed once the builder has a result.
				reifier.Reify(requests)
					.Subscribe(m =>
					{
						m.WriteTo(writer);
						writer.Flush();
						_log("host message: " + m.Type);
					});

				builder.Build(Observable.Return(
						new BuildProject(_projectPath, ImmutableList<string>.Empty, false, false)))
					.Subscribe(m =>
					{
						_log("build message: " + m.Type
							+ (m is Ended e ? " success=" + e.Success : "")
							+ (m is BuildLogged b ? " " + b.Text.Trim() : ""));

						if (m is Ended ended && ended.Success)
						{
							var artifact = PreviewRunner.FindArtifact(_projectPath, _target);
							if (artifact != null && _onBuilt != null)
								_onBuilt(artifact);
						}
					});

				builder.Result
					.Where(result => result.HasValue)
					.Take(1)
					.Subscribe(_ => requests.OnNext(NewRequest()));

				watcher = new FileSystemWatcher(Path.GetDirectoryName(_projectPath), "*.ux")
				{
					IncludeSubdirectories = true,
					EnableRaisingEvents = true
				};

				Observable.FromEventPattern<FileSystemEventHandler, FileSystemEventArgs>(
						h => watcher.Changed += h, h => watcher.Changed -= h)
					.Throttle(TimeSpan.FromMilliseconds(300))
					.Subscribe(_ =>
					{
						_log("UX changed, recompiling");
						requests.OnNext(NewRequest());
					});
			}
			catch (Exception e)
			{
				_log("Failed to generate bytecode: " + e.Message);
			}
		}

		GenerateBytecode NewRequest()
		{
			var project = Project.Load(_projectPath);
			var files = project.UXFiles
				.Select(f => new UxFileContents
				{
					Path = Path.Combine(project.RootDirectory, f.NativePath),
					Contents = File.ReadAllText(Path.Combine(project.RootDirectory, f.NativePath))
				})
				.ToImmutableList();

			return new GenerateBytecode(Guid.NewGuid(), files);
		}

		public void Dispose()
		{
			_running = false;
			_listener.Stop();
		}
	}
}
