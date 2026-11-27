using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using Outracks;
using Outracks.Simulator;
using Outracks.Simulator.Parser;
using Outracks.Simulator.Protocol;
using Uno.ProjectFormat;

namespace Fuse.Preview
{
	// One connected preview app: checks its hello, then sends it the compiled UX and the files
	// it uses, again whenever the project changes, and prints what the app sends back. Runs
	// until the app disconnects or the preview stops.
	sealed class AppSession
	{
		readonly TcpClient _client;
		readonly PreviewConnection _connection;
		readonly string _projectPath;
		readonly TargetBuilds _builds;
		readonly UxCompiler _compiler;
		readonly AppOutput _output;
		readonly IObservable<IList<string>> _changes;
		readonly CodeRebuilds _rebuilds;
		readonly object _sendLock = new object();
		readonly object _compileLock = new object();
		BinaryWriter _writer;

		// The build the UX is compiled against, null until there is one.
		volatile ProjectBuild _uxBuild;

		// UX changed while the app was rebuilt, and was not compiled since.
		volatile bool _uxChangedWhileRebuilding;

		public AppSession(TcpClient client, PreviewConnection connection, string projectPath,
			TargetBuilds builds, UxCompiler compiler, AppOutput output,
			IObservable<IList<string>> changes, CodeRebuilds rebuilds)
		{
			_client = client;
			_connection = connection;
			_projectPath = projectPath;
			_builds = builds;
			_compiler = compiler;
			_output = output;
			_changes = changes;
			_rebuilds = rebuilds;
		}

		// Sends a message to the app; an app that went away is noticed by the read loop.
		public void Send(IBinaryMessage message)
		{
			try
			{
				lock (_sendLock)
				{
					message.WriteTo(_writer);
					_writer.Flush();
				}
				PreviewLog.Debug("host message: " + AppOutput.Describe(message));
			}
			catch (IOException e)
			{
				PreviewLog.Debug("Failed to send " + message.Type + " to the app: " + e.Message);
			}
			catch (Exception e)
			{
				PreviewLog.Error("Failed to send " + message.Type + " to the app: " + e.Message);
			}
		}

		// Serves the app; onReady is called once it may get messages from elsewhere (Broadcast).
		public void Run(Func<bool> running, Action onReady)
		{
			using (_client)
			using (var stream = _client.GetStream())
			using (var reader = new BinaryReader(stream))
			using (_writer = new BinaryWriter(stream))
			{
				PreviewLog.Debug("Preview client connected from " + _client.Client.RemoteEndPoint);

				if (!Greet(reader))
					return;

				Send(new DebugLog("host", "host", "connected"));
				onReady();

				var rebuild = _rebuilds.Status;
				if (rebuild != null)
					Send(rebuild);

				using (var assets = new PreviewAssets(_projectPath, _builds.BundleBaseline, PreviewLog.Info))
				using (_builds.UxBuild.Subscribe(build => OnUxBuild(build, assets)))
				using (_changes.Subscribe(paths => OnChanged(paths, assets)))
				using (_rebuilds.Ended.Subscribe(installed => OnRebuilt(installed, assets)))
				{
					ReadUntilDisconnected(reader, running);
				}

				PreviewLog.Info("Preview app disconnected");
			}
		}

		// The app's first message says which protocol it speaks and proves, with the token built
		// into it, that it was built from this project. Anything else gets an error the app
		// shows, and the connection is closed. Apps that connected to several addresses close
		// the extra connections without a word, which is not worth reporting.
		bool Greet(BinaryReader reader)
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
				return false;
			}

			var refusal = Refusal(first.TryParse(Hello.MessageType, Hello.ReadDataFrom));
			if (refusal == null)
				return true;

			PreviewLog.Error("Refused a preview app at " + _client.Client.RemoteEndPoint + ": " + refusal);
			var error = new ExceptionInfo(Outracks.Simulator.Bytecode.TypeName.Parse(Hello.RefusedType), refusal, "", ImmutableList<ExceptionInfo>.Empty);
			Send(new Error(error));
			return false;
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

			return null;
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
				}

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

			lock (assets)
				foreach (var update in assets.Changed())
					Send(update);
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

				fromApp.Report(message);
			}
		}

		// The project's UX files as they are now; None if one could not be read, e.g. while an
		// editor saves it.
		Optional<System.Collections.Immutable.ImmutableList<UxFileContents>> ReadUxFiles(List<BuildIssueDetected> issues)
		{
			try
			{
				var project = Project.Load(_projectPath);
				return System.Collections.Immutable.ImmutableList.CreateRange(project.UXFiles
					.Select(f => Path.Combine(project.RootDirectory, f.NativePath))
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
