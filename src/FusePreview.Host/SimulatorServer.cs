using System;
using System.Collections.Generic;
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
		readonly string _projectPath;
		readonly string _target;
		readonly Action<string> _onBuilt;
		readonly Builder _builder;
		readonly Reifier _reifier;

		volatile bool _built;
		volatile IReadOnlyDictionary<string, string> _bundleBaseline = new Dictionary<string, string>();
		bool _running = true;

		public SimulatorServer(int port, int proxyPort, string projectPath, string unoVersion, string target,
			Action<string> onBuilt)
		{
			_projectPath = projectPath;
			_target = target;
			_onBuilt = onBuilt;

			_builder = new Builder(new UnoBuild(unoVersion, PreviewRunner.TargetFor(target), proxyPort));
			_reifier = new Reifier(_builder);

			_listener = new TcpListener(IPAddress.Any, port);
			_listener.Start();
			new Thread(AcceptLoop) { IsBackground = true }.Start();

			PreviewLog.Debug("Simulator host listening on port " + port);
			StartBuild();
		}

		void StartBuild()
		{
			_bundleBaseline = PreviewAssets.SnapshotBundle(_projectPath, PreviewLog.Info);
			_builder.Build(Observable.Return(
					new BuildProject(_projectPath, ImmutableList<string>.Empty, false, false)))
				.Subscribe(m =>
				{
					// Show the build output as uno writes it. Issues are part of that output, and a
					// failed build is reported below.
					if (m is BuildLogged logged && logged.Text.Trim().Length > 0)
						PreviewLog.Info(logged.Text.TrimEnd());

					if (m is Ended ended)
					{
						// A failed build must not hand over the previous artifact: the app
						// would connect to a host that has no build and only ask to rebuild.
						if (!ended.Success)
						{
							PreviewLog.Error("Build failed, not launching the preview app.");
							return;
						}

						PreviewLog.Info("Build succeeded");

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

				// Apps try every address they were given and drop the ones they do not use, so a
				// client may be gone before it is greeted; that must not take the host down.
				new Thread(() =>
				{
					try
					{
						Serve(client);
					}
					catch (Exception e)
					{
						PreviewLog.Debug("Preview client dropped: " + (e.InnerException ?? e).Message);
					}
				}) { IsBackground = true }.Start();
			}
		}

		void Serve(TcpClient client)
		{
			using (client)
			using (var stream = client.GetStream())
			using (var reader = new BinaryReader(stream))
			using (var writer = new BinaryWriter(stream))
			{
				PreviewLog.Debug("Preview client connected from " + client.Client.RemoteEndPoint);
				BinaryMessage.WriteTo(new DebugLog("host", "host", "connected"), writer);
				writer.Flush();

				var sendLock = new object();
				Action<IBinaryMessage> send = m =>
				{
					try
					{
						lock (sendLock)
						{
							m.WriteTo(writer);
							writer.Flush();
						}
						PreviewLog.Debug("host message: " + Describe(m));
					}
					catch (Exception e)
					{
						PreviewLog.Error("Failed to send " + m.Type + " to the app: " + e.Message);
					}
				};

				var assets = new PreviewAssets(_projectPath, _bundleBaseline, PreviewLog.Info);

				var requests = new Subject<GenerateBytecode>();
				var subscription = _reifier.Reify(requests).Subscribe(
					m =>
					{
						// The bytecode reads the files UX refers to as soon as it runs.
						if (m is BytecodeGenerated generated)
							lock (assets)
								foreach (var update in assets.ForBytecode(generated.Bytecode))
									send(update);

						send(m);

						if (m is BytecodeGenerated)
							PreviewLog.Info("Preview updated");
					},
					e => PreviewLog.Error("Compiling the UX failed: " + e.Message));

				FileSystemWatcher watcher = null;
				IDisposable changes = null;
				try
				{
					SendWhenBuilt(requests);

					var projectDir = Path.GetDirectoryName(_projectPath);
					watcher = new FileSystemWatcher(projectDir)
					{
						IncludeSubdirectories = true,
						EnableRaisingEvents = true
					};

					var changedPaths = Observable.Merge(
							Observable.FromEventPattern<FileSystemEventHandler, FileSystemEventArgs>(
								h => watcher.Changed += h, h => watcher.Changed -= h).Select(e => e.EventArgs.FullPath),
							Observable.FromEventPattern<FileSystemEventHandler, FileSystemEventArgs>(
								h => watcher.Created += h, h => watcher.Created -= h).Select(e => e.EventArgs.FullPath),
							Observable.FromEventPattern<RenamedEventHandler, RenamedEventArgs>(
								h => watcher.Renamed += h, h => watcher.Renamed -= h).Select(e => e.EventArgs.FullPath))
						.Where(path => !IsBuildOutput(projectDir, path))
						.Publish()
						.RefCount();

					// Editors write a file in several steps, so act once each file has settled;
					// a file that keeps changing must not hold back the others.
					changes = changedPaths
						.GroupBy(path => path)
						.SelectMany(writes => writes.Throttle(TimeSpan.FromMilliseconds(300)))
						.Buffer(TimeSpan.FromMilliseconds(100))
						.Where(paths => paths.Count > 0)
						.Subscribe(paths =>
						{
							if (paths.Any(IsMarkup))
							{
								PreviewLog.Info("UX changed, recompiling");
								requests.OnNext(NewRequest());
								return;
							}

							lock (assets)
								foreach (var update in assets.Changed())
									send(update);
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
							PreviewLog.Error("Failed to read a message from the app: " + e.Message);
							break;
						}

						Report(message);
					}
				}
				catch (EndOfStreamException) { }
				catch (IOException) { }
				catch (ObjectDisposedException) { }

				if (changes != null)
					changes.Dispose();
				if (watcher != null)
					watcher.Dispose();

				subscription.Dispose();
				assets.Dispose();
				PreviewLog.Info("Preview app disconnected");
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

		static bool IsMarkup(string path)
		{
			var ext = Path.GetExtension(path);
			return ext == ".ux" || ext == ".unoproj";
		}

		static bool IsBuildOutput(string projectDir, string path)
		{
			var relative = Path.GetRelativePath(projectDir, path).Replace('\\', '/');
			return relative.StartsWith("build/")
				|| relative.Split('/').Any(part => part.StartsWith(".") || part == "node_modules");
		}

		// Messages read off the wire are still raw, so parse the ones worth showing: what the app
		// logs and what it throws are the app's output, the rest is protocol.
		static void Report(IBinaryMessage message)
		{
			var unhandled = message.TryParse(UnhandledException.MessageType, UnhandledException.ReadDataFrom);
			if (unhandled.HasValue)
			{
				PreviewLog.Error("App: " + Describe(unhandled.Value));
				return;
			}

			var log = message.TryParse(DebugLog.MessageType, DebugLog.ReadDataFrom);
			if (log.HasValue)
			{
				PreviewLog.Info("App: " + Describe(log.Value));
				return;
			}

			PreviewLog.Debug("client message: " + message.Type);
		}

		// Build issues are the only messages whose payload matters when a preview stays blank.
		static string Describe(IBinaryMessage message)
		{
			if (message is UnhandledException unhandled)
				return unhandled.ExceptionType + ": " + unhandled.Message
					+ Environment.NewLine + unhandled.StackTrace;

			if (message is DebugLog log)
				return log.Message.Trim();

			if (!(message is BuildIssueDetected issue))
				return message.Type;

			var location = issue.Source.HasValue
				? " at " + issue.Source.Value.File
					+ (issue.Source.Value.Location.HasValue
						? ":" + issue.Source.Value.Location.Value.Line
						: "")
				: "";

			return issue.Severity + ": " + issue.Message + location;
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
