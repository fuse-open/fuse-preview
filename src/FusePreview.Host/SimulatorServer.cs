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
using Outracks.IO;
using Outracks.Simulator;
using Outracks.Simulator.Parser;
using Outracks.Simulator.Protocol;
using Uno.ProjectFormat;

namespace Fuse.Preview
{
	// Hosts the preview: builds the project for each target, accepts preview clients and
	// speaks the simulator protocol (type, byte count, payload). Every connected app gets
	// the same bytecode, compiled against the first build that succeeds.
	public class SimulatorServer : IDisposable
	{
		readonly TcpListener _listener;
		readonly PreviewConnection _connection;
		readonly string _projectPath;
		readonly IReadOnlyList<TargetBuild> _builds;
		readonly Action<string, string> _onBuilt;
		readonly ImmutableList<string> _defines;
		readonly ReplaySubject<Optional<ProjectBuild>> _uxBuild = new ReplaySubject<Optional<ProjectBuild>>(1);
		readonly Reifier _reifier;
		readonly List<LockFile> _locks = new List<LockFile>();
		readonly List<Action<IBinaryMessage>> _clients = new List<Action<IBinaryMessage>>();

		volatile bool _hasUxBuild;
		readonly System.Threading.Tasks.TaskCompletionSource<bool> _allBuilt = new System.Threading.Tasks.TaskCompletionSource<bool>();

		// Completes when every target has been built or given up on: true if all succeeded.
		public System.Threading.Tasks.Task<bool> AllBuilt => _allBuilt.Task;
		volatile IReadOnlyDictionary<string, string> _bundleBaseline = new Dictionary<string, string>();
		bool _running = true;

		// One build serves every target that installs the same app: android and android-emu.
		class TargetBuild
		{
			public string Name;
			public List<string> Targets;
			public Builder Builder;
			public string OutputDir;
		}

		/// <param name="onBuilt">Called with each target and the app built for it.</param>
		public SimulatorServer(PreviewConnection connection, string projectPath, string unoVersion,
			IReadOnlyList<string> targets, Action<string, string> onBuilt, IReadOnlyList<string> defines = null)
		{
			_connection = connection;
			_projectPath = projectPath;
			_defines = (defines ?? new string[0]).ToImmutableList();
			_onBuilt = onBuilt;

			var previewDir = Path.Combine(Path.GetDirectoryName(projectPath), "build", "preview");
			_builds = targets
				.GroupBy(PreviewRunner.BuildName)
				.Select(g => new TargetBuild
				{
					Name = g.Key,
					Targets = g.ToList(),
					Builder = new Builder(new UnoBuild(unoVersion, PreviewRunner.TargetFor(g.First()), connection)),
					OutputDir = Path.Combine(previewDir, g.Key),
				})
				.ToList();

			_reifier = new Reifier(_uxBuild);

			_listener = new TcpListener(connection.ListenAddress, connection.HostPort);
			_listener.Start();
			new Thread(AcceptLoop) { IsBackground = true }.Start();

			PreviewLog.Debug("Simulator host listening on " + connection.ListenAddress + ":" + connection.HostPort);
			new Thread(BuildAll) { IsBackground = true }.Start();
		}

		// Builds one target after the other, in the order given, so the first app is ready as
		// soon as possible; each app is installed while the next one builds.
		void BuildAll()
		{
			var allSucceeded = true;
			try
			{
				allSucceeded = BuildEach();
			}
			catch (Exception e)
			{
				PreviewLog.Error("Building failed: " + e.Message);
				allSucceeded = false;
			}
			finally
			{
				// Without any build, apps that connect are told to rebuild instead of getting nothing.
				if (!_hasUxBuild)
					_uxBuild.OnNext(Optional.None());

				_allBuilt.TrySetResult(allSucceeded);
			}
		}

		bool BuildEach()
		{
			_bundleBaseline = PreviewAssets.SnapshotBundle(_projectPath, PreviewLog.Info);
			var several = _builds.Count > 1;
			var allSucceeded = true;

			foreach (var build in _builds)
			{
				if (!_running)
					return false;

				if (!TryLock(build))
				{
					allSucceeded = false;
					continue;
				}

				if (several)
					PreviewLog.Info("Building " + build.Name);

				var result = Build(build);
				if (!result.HasValue)
				{
					PreviewLog.Error(several
						? build.Name + " build failed, not launching it."
						: "Build failed, not launching the preview app.");
					allSucceeded = false;
					continue;
				}

				PreviewLog.Info(several ? build.Name + " build succeeded" : "Build succeeded");

				// The first build that succeeds is the one UX is compiled against. Publishing it
				// compiles the UX and sends it to apps already connected, which must not hold up
				// the next build.
				if (!_hasUxBuild)
				{
					_hasUxBuild = true;
					ThreadPool.QueueUserWorkItem(_ => _uxBuild.OnNext(result));
				}

				var artifact = PreviewRunner.FindArtifact(build.OutputDir, build.Targets[0]);
				if (artifact == null)
				{
					PreviewLog.Error("The " + build.Name + " build left no app to install in " + build.OutputDir + ".");
					allSucceeded = false;
					continue;
				}

				if (_onBuilt != null)
					foreach (var target in build.Targets)
					{
						var t = target;
						new Thread(() => _onBuilt(t, artifact)) { IsBackground = true }.Start();
					}
			}

			return allSucceeded;
		}

		Optional<ProjectBuild> Build(TargetBuild build)
		{
			using (var ended = new ManualResetEventSlim())
			using (build.Builder
				.Build(Observable.Return(new BuildProject(
					_projectPath, _defines, false, false, build.OutputDir)))
				.Subscribe(m =>
				{
					// Show the build output as uno writes it; issues are part of that output.
					if (m is BuildLogged logged && logged.Text.Trim().Length > 0)
						PreviewLog.Info(logged.Text.TrimEnd());

					if (m is Ended)
						ended.Set();
				}))
			{
				ended.Wait();
			}

			return build.Builder.Result.Take(1).Wait();
		}

		// Two previews of the same project and target would build into the same directory.
		bool TryLock(TargetBuild build)
		{
			try
			{
				Directory.CreateDirectory(build.OutputDir);
				var lockFile = new LockFile(AbsoluteFilePath.Parse(Path.Combine(build.OutputDir, ".lock")));
				lock (_locks)
					_locks.Add(lockFile);
				return true;
			}
			catch (IOException)
			{
				PreviewLog.Error("Another fuse-preview is already previewing " + build.Name + " for this project; skipping " + build.Name + ".");
				return false;
			}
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

				if (!Greet(client, stream, reader, writer))
					return;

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
					catch (IOException e)
					{
						// The app went away; its connection closing says so.
						PreviewLog.Debug("Failed to send " + m.Type + " to the app: " + e.Message);
					}
					catch (Exception e)
					{
						PreviewLog.Error("Failed to send " + m.Type + " to the app: " + e.Message);
					}
				};

				var assets = new PreviewAssets(_projectPath, _bundleBaseline, PreviewLog.Info);
				lock (_clients)
					_clients.Add(send);

				var requests = new Subject<GenerateBytecode>();
				var issues = new List<BuildIssueDetected>();
				var subscription = _reifier.Reify(requests).Subscribe(
					m =>
					{
						if (m is Started)
							issues.Clear();
						else if (m is BuildIssueDetected issue)
							issues.Add(issue);

						// The bytecode reads the files UX refers to as soon as it runs.
						if (m is BytecodeGenerated generated)
							lock (assets)
								foreach (var update in assets.ForBytecode(generated.Bytecode))
									send(update);

						send(m);

						if (m is BytecodeGenerated)
							PreviewLog.Info("Preview updated");

						if (m is Ended ended)
							ReportBuild(ended.Success, issues, send);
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

					string lastLog = null;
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

						Report(message, ref lastLog);
					}
				}
				catch (EndOfStreamException) { }
				catch (IOException) { }
				catch (ObjectDisposedException) { }

				if (changes != null)
					changes.Dispose();
				if (watcher != null)
					watcher.Dispose();

				lock (_clients)
					_clients.Remove(send);
				subscription.Dispose();
				assets.Dispose();
				PreviewLog.Info("Preview app disconnected");
			}
		}

		// The app's first message says which protocol it speaks and proves, with the token built
		// into it, that it was built from this project. Anything else gets an error the app
		// shows, and the connection is closed. Apps that connected to several addresses close
		// the extra connections without a word, which is not worth reporting.
		bool Greet(TcpClient client, NetworkStream stream, BinaryReader reader, BinaryWriter writer)
		{
			IBinaryMessage first;
			// The whole hello has to arrive in time, not just each part of it.
			using (new Timer(_ => client.Close(), null, 10000, Timeout.Infinite))
			try
			{
				first = BinaryMessage.ReadFrom(reader, maxLength: 4096);
			}
			catch (Exception e) when (e is IOException || e is InvalidDataException || e is ObjectDisposedException)
			{
				PreviewLog.Debug("Preview client left before saying hello: " + e.Message);
				return false;
			}

			var hello = first.TryParse(Hello.MessageType, Hello.ReadDataFrom);
			string refusal = null;
			if (!hello.HasValue)
				refusal = "This preview app was built by an older fuse-preview. Stop fuse-preview and start it again to rebuild and reinstall the app.";
			else if (hello.Value.Protocol != Hello.CurrentProtocol)
				refusal = "This preview app was built by a " + (hello.Value.Protocol < Hello.CurrentProtocol ? "older" : "newer")
					+ " fuse-preview (protocol " + hello.Value.Protocol + ", this one speaks " + Hello.CurrentProtocol + ")."
					+ " Stop fuse-preview and start it again to rebuild and reinstall the app.";
			else if (!_connection.IsValidToken(hello.Value.Token))
				refusal = "This app was not built by this fuse-preview for this project, so it may not preview it."
					+ " If it is your preview app, run fuse-preview again to reinstall it.";

			if (refusal == null)
				return true;

			PreviewLog.Error("Refused a preview app at " + client.Client.RemoteEndPoint + ": " + refusal);
			try
			{
				var error = new ExceptionInfo(Outracks.Simulator.Bytecode.TypeName.Parse(Hello.RefusedType), refusal, "", ImmutableList<ExceptionInfo>.Empty);
				BinaryMessage.WriteTo(new Error(error), writer);
				writer.Flush();
			}
			catch (IOException) { }
			return false;
		}

		// Sends a message to every connected app; returns how many there are.
		public int Broadcast(IBinaryMessage message)
		{
			Action<IBinaryMessage>[] clients;
			lock (_clients)
				clients = _clients.ToArray();

			foreach (var send in clients)
				send(message);

			return clients.Length;
		}

		void SendWhenBuilt(Subject<GenerateBytecode> requests)
		{
			_uxBuild.Where(result => result.HasValue).Take(1)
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

		// Prints what the UX compiler found and tells the apps when the UX does not compile, so
		// they can show it. Apps that do not know UxCompileFailed ignore it.
		void ReportBuild(bool success, List<BuildIssueDetected> issues, Action<IBinaryMessage> send)
		{
			var projectDir = Path.GetDirectoryName(_projectPath);
			var lines = issues
				.Where(i => i.Severity != BuildIssueType.Message)
				.Select(i => FormatIssue(i, projectDir))
				.Distinct()
				.ToArray();

			if (success)
			{
				if (lines.Length > 0)
					ReportOnce(string.Join(Environment.NewLine, lines), error: false);
				return;
			}

			if (lines.Length == 0)
				lines = new[] { "The UX did not compile, and the compiler gave no reason. Run with -v for details." };

			ReportOnce("The UX did not compile:" + Environment.NewLine + "  "
				+ string.Join(Environment.NewLine + "  ", lines), error: true);
			send(new UxCompileFailed(lines));
		}

		// "MainView.ux:12: error: ...", with the path relative to the project.
		static string FormatIssue(BuildIssueDetected issue, string projectDir)
		{
			var severity = issue.Severity == BuildIssueType.Warning ? "warning" : "error";
			if (!issue.Source.HasValue || string.IsNullOrEmpty(issue.Source.Value.File))
				return severity + ": " + issue.Message;

			var source = issue.Source.Value;
			var file = source.File;
			var relative = Path.GetRelativePath(projectDir, file);
			if (!relative.StartsWith(".."))
				file = relative;

			var line = source.Location.HasValue ? ":" + source.Location.Value.Line : "";
			return file + line + ": " + severity + ": " + issue.Message;
		}

		// Every connected app compiles the same UX, so with several apps the same issues come
		// in once per app; print them once.
		readonly object _reportLock = new object();
		string _lastReport;
		DateTime _lastReportTime;

		void ReportOnce(string text, bool error)
		{
			lock (_reportLock)
			{
				var now = DateTime.UtcNow;
				if (text == _lastReport && now - _lastReportTime < TimeSpan.FromSeconds(3))
					return;
				_lastReport = text;
				_lastReportTime = now;
			}

			if (error)
				PreviewLog.Error(text);
			else
				PreviewLog.Info(text);
		}

		// Messages read off the wire are still raw, so parse the ones worth showing: what the app
		// logs, reports and throws are the app's output, the rest is protocol.
		// Fuse logs an unhandled exception (with more detail, e.g. where in the JavaScript) just
		// before the app reports it, so a report repeating the last log line is not printed.
		static void Report(IBinaryMessage message, ref string lastLog)
		{
			var unhandled = message.TryParse(UnhandledException.MessageType, UnhandledException.ReadDataFrom);
			if (unhandled.HasValue)
			{
				var e = unhandled.Value;
				var alreadyLogged = lastLog != null && lastLog.StartsWith(e.ExceptionType + ": " + e.Message);
				lastLog = null;
				if (!alreadyLogged)
					PreviewLog.Error("App: " + Describe(e));
				return;
			}

			// Fuse.Diagnostics reports, e.g. a failed binding or a JavaScript error. Details is
			// the whole report, starting with its kind ("Error: ...", "Warning: ...").
			var diagnostic = message.TryParse(Diagnostic.MessageType, Diagnostic.ReadDataFrom);
			if (diagnostic.HasValue)
			{
				var text = "App: " + (diagnostic.Value.Details ?? diagnostic.Value.Message).Replace("\t", "  ").TrimEnd();
				if (text.StartsWith("App: Error") || text.StartsWith("App: InternalError"))
					PreviewLog.Error(text);
				else
					PreviewLog.Info(text);
				return;
			}

			var log = message.TryParse(DebugLog.MessageType, DebugLog.ReadDataFrom);
			if (log.HasValue)
			{
				lastLog = Describe(log.Value);
				PreviewLog.Info("App: " + lastLog);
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
			lock (_locks)
				foreach (var l in _locks)
					l.Dispose();
		}
	}
}
