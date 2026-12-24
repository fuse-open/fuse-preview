using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Outracks;
using Outracks.Simulator;
using Outracks.Simulator.Parser;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// One connected preview app: checks its hello, then sends it the compiled UX and the files
	// it uses, again whenever the project changes, and prints what the app sends back. Runs
	// until the app disconnects or the preview stops. A tool on this machine that controls the
	// preview (PreviewControl) connects the same way, but says hello with the control role.
	sealed class AppSession
	{
		// A write that takes longer means the app stopped reading, e.g. paused in a debugger. The
		// stream may then hold half a message, so the connection is closed and the app reconnects.
		const int SendTimeoutMilliseconds = 30000;

		readonly TcpClient _client;
		readonly PreviewConnection _connection;
		readonly string _projectPath;
		readonly TargetBuilds _builds;
		readonly UxCompiler _compiler;
		readonly AppOutput _output;
		readonly IObservable<IList<string>> _changes;
		readonly CodeRebuilds _rebuilds;
		readonly IDesignState _design;
		readonly PreviewEvents _events;
		readonly Action<AppSession, ElementSelected> _onSelected;
		readonly Func<AppQuery, IBinaryMessage> _ask;
		// What the app reports for the dashboard: AppMetrics and AppNetwork.
		readonly Action<AppSession, IBinaryMessage> _onReport;

		// Questions sent to the app (Ask), by id, until it answers or disconnects.
		readonly ConcurrentDictionary<int, TaskCompletionSource<AppAnswer>> _questions = new ConcurrentDictionary<int, TaskCompletionSource<AppAnswer>>();

		// Problems the app reports at run time (Fuse diagnostics), by id, for editors.
		readonly Dictionary<int, ProjectIssue> _appIssues = new Dictionary<int, ProjectIssue>();
		readonly string _appIssuesSource = "app " + Guid.NewGuid().ToString("N");
		readonly object _compileLock = new object();

		// Written by a thread of its own, so a caller is never held up by an app that stopped
		// reading, e.g. one broadcasting to every app while it holds the design lock.
		readonly BlockingCollection<IBinaryMessage> _outgoing = new BlockingCollection<IBinaryMessage>();
		BinaryWriter _writer;
		Thread _writing;

		// The build the UX is compiled against, null until there is one.
		volatile ProjectBuild _uxBuild;

		// UX changed while the app was rebuilt, and was not compiled since.
		volatile bool _uxChangedWhileRebuilding;

		public AppSession(TcpClient client, PreviewConnection connection, string projectPath,
			TargetBuilds builds, UxCompiler compiler, AppOutput output,
			IObservable<IList<string>> changes, CodeRebuilds rebuilds, IDesignState design,
			PreviewEvents events, Action<AppSession, ElementSelected> onSelected, Func<AppQuery, IBinaryMessage> ask,
			Action<AppSession, IBinaryMessage> onReport)
		{
			_client = client;
			_connection = connection;
			_projectPath = projectPath;
			_builds = builds;
			_compiler = compiler;
			_output = output;
			_changes = changes;
			_rebuilds = rebuilds;
			_design = design;
			_events = events;
			_onSelected = onSelected;
			_ask = ask;
			_onReport = onReport;
			_client.SendTimeout = SendTimeoutMilliseconds;
		}

		// Queues a message for the app, in order; an app that went away is noticed by the read loop.
		public void Send(IBinaryMessage message)
		{
			try
			{
				_outgoing.Add(message);
			}
			catch (InvalidOperationException)
			{
				PreviewLog.Debug("Not sending " + message.Type + ": the connection is closed");
			}
		}

		void WriteLoop()
		{
			foreach (var message in _outgoing.GetConsumingEnumerable())
			{
				try
				{
					message.WriteTo(_writer);
					_writer.Flush();
					PreviewLog.Debug("host message: " + AppOutput.Describe(message, fromHost: true));
				}
				catch (Exception e)
				{
					if (e is IOException || e is ObjectDisposedException || e is SocketException)
						PreviewLog.Debug("Failed to send " + message.Type + " to the app: " + e.Message);
					else
						PreviewLog.Error("Failed to send " + message.Type + " to the app: " + e.Message);

					// The read loop then ends, and the session with it.
					_outgoing.CompleteAdding();
					_client.Close();
					return;
				}
			}
		}

		// Writes what was queued, and stops the writer.
		void FinishWriting()
		{
			_outgoing.CompleteAdding();
			_writing.Join();
		}

		// Serves the app; onReady is called once it may get messages from elsewhere (Broadcast).
		public void Run(Func<bool> running, Action onReady)
		{
			using (_client)
			using (var stream = _client.GetStream())
			using (var reader = new BinaryReader(stream))
			using (_writer = new BinaryWriter(stream))
			{
				_writing = new Thread(WriteLoop) { IsBackground = true, Name = "fuse-preview app writer" };
				_writing.Start();
				try
				{
					Serve(reader, running, onReady);
				}
				finally
				{
					FinishWriting();
				}
			}
		}

		void Serve(BinaryReader reader, Func<bool> running, Action onReady)
		{
			PreviewLog.Debug("Preview client connected from " + _client.Client.RemoteEndPoint);

			var hello = Greet(reader);
			if (hello == null)
				return;

			// Control tools wait for this before they send a command, so a refusal is never lost
			// to commands the host did not read.
			Send(new DebugLog("host", "host", "connected"));

			if (hello.Role == Hello.ControlRole)
			{
				ServeControl(reader, running);
				return;
			}

			onReady();

			var rebuild = _rebuilds.Status;
			if (rebuild != null)
				Send(rebuild);

			var assets = new PreviewAssets(_projectPath, _builds.BundleBaseline, _compiler.Transpiler, PreviewLog.Info);
			using (_builds.UxBuild.Subscribe(build => OnUxBuild(build, assets)))
			using (_changes.Subscribe(paths => OnChanged(paths, assets)))
			using (_rebuilds.Ended.Subscribe(installed => OnRebuilt(installed, assets)))
			{
				try
				{
					ReadUntilDisconnected(reader, running);
				}
				finally
				{
					_events.SetIssues(_appIssuesSource, new ProjectIssue[0]);
					foreach (var question in _questions)
						if (_questions.TryRemove(question.Key, out var pending))
							pending.TrySetResult(new AppAnswer(question.Key, false, "The app disconnected before it answered."));
				}
			}

			PreviewLog.Info("Preview app disconnected");
		}

		// The app's first message says which protocol it speaks and proves, with the token built
		// into it, that it was built from this project. Anything else gets an error the app
		// shows, and the connection is closed. Apps that connected to several addresses close
		// the extra connections without a word, which is not worth reporting. Returns the hello,
		// or null if the connection is to be closed.
		Hello Greet(BinaryReader reader)
		{
			IBinaryMessage first;
			// The whole hello has to arrive in time, not just each part of it.
			using (new Timer(_ => _client.Close(), null, 10000, Timeout.Infinite))
			try
			{
				first = BinaryMessage.ReadFrom(reader, maxLength: 4096);
			}
			catch (Exception e) when (e is IOException || e is InvalidDataException || e is ObjectDisposedException)
			{
				PreviewLog.Debug("Preview client left before saying hello: " + e.Message);
				return null;
			}

			var hello = first.TryParse(Hello.MessageType, Hello.ReadDataFrom);
			var control = hello.HasValue && hello.Value.Role == Hello.ControlRole;
			var refusal = control ? ControlRefusal(hello.Value) : Refusal(hello);
			if (refusal == null)
				return hello.Value;

			PreviewLog.Error("Refused " + (control ? "a control connection" : "a preview app") + " from " + _client.Client.RemoteEndPoint + ": " + refusal);
			var error = new ExceptionInfo(Outracks.Simulator.Bytecode.TypeName.Parse(Hello.RefusedType), refusal, "", ImmutableList<ExceptionInfo>.Empty);
			Send(new Error(error));
			CloseAfterRefusal(reader);
			return null;
		}

		// Closing a socket with unread data resets the connection, and on Windows the peer then
		// loses the error it has not read yet. So the host stops sending, and reads whatever the
		// client sent after its hello until it closes too, for a second at most.
		void CloseAfterRefusal(BinaryReader reader)
		{
			FinishWriting();
			try
			{
				_client.Client.Shutdown(SocketShutdown.Send);
				_client.ReceiveTimeout = 1000;
				var buffer = new byte[4096];
				var time = Stopwatch.StartNew();
				while (time.ElapsedMilliseconds < 1000 && reader.BaseStream.Read(buffer, 0, buffer.Length) > 0)
				{
				}
			}
			catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException)
			{
			}
		}

		string Refusal(Optional<Hello> hello)
		{
			const string restart = " Stop fuse-preview and start it again to rebuild and reinstall the app.";

			if (!hello.HasValue)
				return "This preview app was built by an older fuse-preview." + restart;

			if (hello.Value.Protocol != Hello.CurrentProtocol)
				return "This preview app was built by a " + (hello.Value.Protocol < Hello.CurrentProtocol ? "older" : "newer")
					+ " fuse-preview (protocol " + hello.Value.Protocol + ", this one speaks " + Hello.CurrentProtocol + ")." + restart;

			if (!_connection.IsValidToken(hello.Value.Token))
				return "This app was not built by this fuse-preview for this project, so it may not preview it."
					+ " If it is your preview app, run fuse-preview again to reinstall it.";

			if (hello.Value.Role != Hello.AppRole)
				return "This fuse-preview does not know the role '" + hello.Value.Role + "'; it may be older than the program connecting.";

			return null;
		}

		// Control tools read the token from the project's build folder, so they have to run on
		// this machine; with --lan the host also listens on the network, which must not let
		// anyone else steer the apps.
		string ControlRefusal(Hello hello)
		{
			var remote = (_client.Client.RemoteEndPoint as System.Net.IPEndPoint)?.Address;
			if (remote == null || !System.Net.IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote))
				return "Only programs on this machine can control the preview.";

			if (hello.Protocol != Hello.CurrentProtocol)
				return "The running preview was started by a different version of fuse-preview (it speaks protocol "
					+ Hello.CurrentProtocol + ", this command " + hello.Protocol + "). Use the same version for both.";

			if (!_connection.IsValidToken(hello.Token))
				return "The preview on this port is not this project's, or was started before the project's"
					+ " build/preview/.token changed.";

			return null;
		}

		// Reads what the control tool sends until it disconnects, and answers each message.
		void ServeControl(BinaryReader reader, Func<bool> running)
		{
			PreviewLog.Debug("Control client connected from " + _client.Client.RemoteEndPoint);
			var control = new PreviewControl(_design, _projectPath, PreviewLog.Info);
			IDisposable subscription = null;
			try
			{
				while (running())
				{
					IBinaryMessage message;
					try
					{
						message = BinaryMessage.ReadFrom(reader, maxLength: 64 * 1024);
					}
					catch (Exception e) when (e is EndOfStreamException || e is IOException || e is ObjectDisposedException || e is InvalidDataException)
					{
						return;
					}

					PreviewLog.Debug("control message: " + message.Type);

					// Answered first: the tool waits for the answer before it reads events.
					var command = message.TryParse(PreviewCommand.MessageType, PreviewCommand.ReadDataFrom);
					if (command.HasValue && command.Value.Name == PreviewCommand.Subscribe && subscription == null)
					{
						Send(new DebugLog("host", "host", "subscribed"));
						subscription = _events.Subscribe(Send);
						continue;
					}

					var query = message.TryParse(AppQuery.MessageType, AppQuery.ReadDataFrom);
					if (query.HasValue)
					{
						Send(_ask(query.Value));
						continue;
					}

					Send(control.Handle(message));
				}
			}
			finally
			{
				subscription?.Dispose();
			}
		}

		// Asks the app something for a debugging tool; the answer comes in on the read loop.
		public Task<AppAnswer> Ask(AppQuery query)
		{
			var answer = new TaskCompletionSource<AppAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
			_questions[query.Id] = answer;
			Send(query);
			return answer.Task;
		}

		// The UX is compiled once there is a build to compile it against. An app installed
		// again by a rebuild reconnects, so a later build is only kept for compiling against.
		void OnUxBuild(Optional<ProjectBuild> build, PreviewAssets assets)
		{
			var first = _uxBuild == null;
			if (build.HasValue)
				_uxBuild = build.Value;

			if (first)
				CompileAndSend(assets);
		}

		// Compiles the UX and sends the app the bytecode and the files it reads, or why the UX
		// does not compile.
		void CompileAndSend(PreviewAssets assets)
		{
			lock (_compileLock)
			{
				var build = _uxBuild;
				if (build == null)
				{
					Send(new UxCompileFailed(new[] { "The app did not build, so its UX cannot be compiled. The fuse-preview terminal says why." }));
					return;
				}

				var issues = new List<BuildIssueDetected>();
				var bytecode = ReadUxFiles(issues).SelectMany(files => _compiler.Compile(build, files, issues));
				if (bytecode.HasValue)
				{
					// The bytecode reads the files UX refers to as soon as it runs.
					lock (assets)
						foreach (var update in assets.ForBytecode(bytecode.Value))
							Send(update);

					Send(new BytecodeGenerated(bytecode.Value));
					PreviewLog.Info("Preview updated");
					IdleMemory.ReleaseSoon();
				}

				_events.SetIssues("ux", issues);
				var failed = _output.ReportCompile(bytecode.HasValue, issues);
				if (failed != null)
					Send(failed);
			}
		}

		void OnChanged(IList<string> paths, PreviewAssets assets)
		{
			if (paths.Any(ProjectChanges.IsMarkup))
			{
				// The UX may use code this app does not have yet.
				if (_rebuilds.IsRebuilding)
				{
					_uxChangedWhileRebuilding = true;
					return;
				}

				PreviewLog.Info("UX changed, recompiling");
				CompileAndSend(assets);
				return;
			}

			// As for UX changes, tell the dashboard and wait_for_reload when we have
			// sent the new files. A save of an unchanged file sends nothing.
			var sent = false;
			lock (assets)
				foreach (var update in assets.Changed())
				{
					Send(update);
					sent = true;
				}
			if (sent)
				PreviewLog.Info("Preview updated");
		}

		// An app installed again starts over with the UX as it is; one that was not, because the
		// build failed, gets the UX saved meanwhile.
		void OnRebuilt(bool installed, PreviewAssets assets)
		{
			if (installed || !_uxChangedWhileRebuilding)
				return;

			_uxChangedWhileRebuilding = false;
			PreviewLog.Info("UX changed, recompiling");
			CompileAndSend(assets);
		}

		void ReadUntilDisconnected(BinaryReader reader, Func<bool> running)
		{
			var fromApp = new AppOutput.FromApp();
			while (running())
			{
				IBinaryMessage message;
				try
				{
					message = BinaryMessage.ReadFrom(reader);
				}
				catch (Exception e) when (e is EndOfStreamException || e is IOException || e is ObjectDisposedException)
				{
					return;
				}
				catch (Exception e)
				{
					PreviewLog.Error("Failed to read a message from the app: " + e.Message);
					return;
				}

				var answer = message.TryParse(AppAnswer.MessageType, AppAnswer.ReadDataFrom);
				if (answer.HasValue)
				{
					if (_questions.TryRemove(answer.Value.Id, out var question))
						question.TrySetResult(answer.Value);
					continue;
				}

				var selected = message.TryParse(ElementSelected.MessageType, ElementSelected.ReadDataFrom);
				if (selected.HasValue)
				{
					_onSelected(this, selected.Value);
					continue;
				}

				if (message.Type == AppMetrics.MessageType || message.Type == AppNetwork.MessageType)
				{
					_onReport(this, message);
					continue;
				}

				// A switch in the app's developer menu: on or off for every app, as from the terminal.
				var command = message.TryParse(PreviewCommand.MessageType, PreviewCommand.ReadDataFrom);
				if (command.HasValue)
				{
					OnMenuCommand(command.Value.Name);
					continue;
				}

				TrackAppIssue(message);
				fromApp.Report(message);
			}
		}

		void OnMenuCommand(string name)
		{
			if (name == PreviewCommand.DesignOn || name == PreviewCommand.DesignOff)
			{
				var on = name == PreviewCommand.DesignOn;
				_design.SetDesignMode(on);
				PreviewLog.Info(on ? "Design mode on, from the app's developer menu." : "Design mode off, from the app's developer menu.");
			}
			else if (Tools.Parse(name, out var tool, out var on))
			{
				_design.SetTool(tool, on);
				PreviewLog.Info(Tools.Describe(tool) + (on ? " on" : " off") + ", from the app's developer menu.");
			}
		}

		// Fuse reports a problem (Diagnostic) and takes it back when it is over (DismissDiagnostic),
		// e.g. a binding to data that is not there, or a JavaScript error.
		void TrackAppIssue(IBinaryMessage message)
		{
			var diagnostic = message.TryParse(Diagnostic.MessageType, Diagnostic.ReadDataFrom);
			if (diagnostic.HasValue)
			{
				var d = diagnostic.Value;
				if (string.IsNullOrEmpty(d.SourceFile))
					return;
				var file = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(_projectPath), d.SourceFile));
				var details = d.Details ?? "";
				// Details starts with the kind, as the terminal shows it (AppOutput).
				var isError = details.StartsWith("Error") || details.StartsWith("InternalError");
				var issue = new ProjectIssue(file, Math.Max(d.LineNumber, 1), 0, isError, d.Message);
				lock (_appIssues)
				{
					_appIssues[d.DiagnosticId] = issue;
					_events.SetIssues(_appIssuesSource, _appIssues.Values.ToList());
				}
				return;
			}

			var dismissed = message.TryParse(DismissDiagnostic.MessageType, DismissDiagnostic.ReadDataFrom);
			if (dismissed.HasValue)
				lock (_appIssues)
					if (_appIssues.Remove(dismissed.Value.DiagnosticId))
						_events.SetIssues(_appIssuesSource, _appIssues.Values.ToList());
		}

		// The project's UX files as they are now; None if one could not be read, e.g. while an
		// editor saves it.
		Optional<System.Collections.Immutable.ImmutableList<UxFileContents>> ReadUxFiles(List<BuildIssueDetected> issues)
		{
			try
			{
				return System.Collections.Immutable.ImmutableList.CreateRange(UxFiles.Of(_projectPath)
					.Select(path => new UxFileContents { Path = path, Contents = File.ReadAllText(path) }));
			}
			catch (Exception e)
			{
				issues.Add(new BuildIssueDetected(BuildIssueType.Error, e.Message, Optional.None()));
				return Optional.None();
			}
		}
	}
}
