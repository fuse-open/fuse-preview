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
	// Hosts the preview: builds the project once, accepts preview clients and
	// speaks the simulator protocol (type, byte count, payload).
	public class SimulatorServer : IDisposable
	{
		readonly TcpListener _listener;
		readonly Action<string> _log;
		readonly string _projectPath;
		readonly string _target;
		readonly Action<string> _onBuilt;
		readonly Builder _builder;
		readonly Reifier _reifier;

		volatile bool _built;
		bool _running = true;

		public SimulatorServer(int port, int proxyPort, string projectPath, string unoVersion, string target,
			Action<string> onBuilt, Action<string> log)
		{
			_log = log;
			_projectPath = projectPath;
			_target = target;
			_onBuilt = onBuilt;

			_builder = new Builder(new UnoBuild(unoVersion, PreviewRunner.TargetFor(target), proxyPort));
			_reifier = new Reifier(_builder);

			_listener = new TcpListener(IPAddress.Any, port);
			_listener.Start();
			new Thread(AcceptLoop) { IsBackground = true }.Start();

			_log("Simulator host listening on port " + port);
			StartBuild();
		}

		void StartBuild()
		{
			_builder.Build(Observable.Return(
					new BuildProject(_projectPath, ImmutableList<string>.Empty, false, false)))
				.Subscribe(m =>
				{
					_log("build message: " + m.Type
						+ (m is Ended e ? " success=" + e.Success : "")
						+ (m is BuildLogged b ? " " + b.Text.Trim() : ""));

					if (m is Ended ended)
					{
						// The android backend unwinds with CilBackendEarlyOut after writing
						// the APK, so there the artifact decides success. Elsewhere a failed
						// build must not hand over the previous one.
						if (!ended.Success && !_target.StartsWith("android"))
							return;

						var artifact = PreviewRunner.FindArtifact(_projectPath, _target);
						if (artifact == null)
							return;

						_built = true;

						if (_onBuilt != null)
							_onBuilt(artifact);
					}
				});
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
				catch (SocketException) { return; }
				catch (InvalidOperationException) { return; }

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

				var requests = new Subject<GenerateBytecode>();
				var subscription = _reifier.Reify(requests).Subscribe(
					m =>
					{
						try
						{
							m.WriteTo(writer);
							writer.Flush();
							_log("host message: " + m.Type);
						}
						catch (Exception e)
						{
							_log("failed to send " + m.Type + ": " + e.Message);
						}
					},
					e => _log("reify failed: " + e.Message));

				FileSystemWatcher watcher = null;
				try
				{
					SendWhenBuilt(requests);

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

					while (_running)
					{
						IBinaryMessage message;
						try
						{
							message = BinaryMessage.ReadFrom(reader);
						}
						catch (EndOfStreamException) { break; }
						catch (IOException) { break; }
						catch (ObjectDisposedException) { break; }
						catch (Exception e)
						{
							_log("failed to read a client message: " + e.Message);
							break;
						}

						_log("client message: " + message.Type);
					}
				}
				catch (EndOfStreamException) { }
				catch (IOException) { }
				catch (ObjectDisposedException) { }

				if (watcher != null)
					watcher.Dispose();

				subscription.Dispose();
				_log("Preview client disconnected");
			}
		}

		void SendWhenBuilt(Subject<GenerateBytecode> requests)
		{
			if (_built)
			{
				requests.OnNext(NewRequest());
				return;
			}

			_builder.Result.Where(result => result.HasValue).Take(1)
				.Subscribe(_ => requests.OnNext(NewRequest()));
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
