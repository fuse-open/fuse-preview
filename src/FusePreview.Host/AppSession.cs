using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using Outracks;
using Outracks.Simulator;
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
		readonly Reifier _reifier;
		readonly AppOutput _output;
		readonly IObservable<IList<string>> _changes;
		readonly CodeRebuilds _rebuilds;
		readonly object _sendLock = new object();
		BinaryWriter _writer;

		// UX changed while the app was rebuilt, and was not compiled since.
		volatile bool _uxChangedWhileRebuilding;

		public AppSession(TcpClient client, PreviewConnection connection, string projectPath,
			TargetBuilds builds, Reifier reifier, AppOutput output,
			IObservable<IList<string>> changes, CodeRebuilds rebuilds)
		{
			_client = client;
			_connection = connection;
			_projectPath = projectPath;
			_builds = builds;
			_reifier = reifier;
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

				var assets = new PreviewAssets(_projectPath, _builds.BundleBaseline, PreviewLog.Info);
				var requests = new Subject<GenerateBytecode>();
				using (assets)
				using (SendCompiledUx(requests, assets))
				using (_builds.UxBuild.Where(b => b.HasValue).Take(1).Subscribe(_ => requests.OnNext(NewRequest())))
				using (_changes.Subscribe(paths => OnChanged(paths, requests, assets)))
				using (_rebuilds.Ended.Subscribe(installed => OnRebuilt(installed, requests)))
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

		// Compiles the UX for each request and sends the result, with the files it reads.
		IDisposable SendCompiledUx(IObservable<GenerateBytecode> requests, PreviewAssets assets)
		{
			var issues = new List<BuildIssueDetected>();
			return _reifier.Reify(requests).Subscribe(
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
								Send(update);

					Send(m);

					if (m is BytecodeGenerated)
						PreviewLog.Info("Preview updated");

					// Apps that do not know UxCompileFailed ignore it.
					if (m is Ended ended)
					{
						var failed = _output.ReportCompile(ended.Success, issues);
						if (failed != null)
							Send(failed);
					}
				},
				e => PreviewLog.Error("Compiling the UX failed: " + e.Message));
		}

		void OnChanged(IList<string> paths, IObserver<GenerateBytecode> requests, PreviewAssets assets)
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
				requests.OnNext(NewRequest());
				return;
			}

			lock (assets)
				foreach (var update in assets.Changed())
					Send(update);
		}

		// An app installed again starts over with the UX as it is; one that was not, because the
		// build failed, gets the UX saved meanwhile.
		void OnRebuilt(bool installed, IObserver<GenerateBytecode> requests)
		{
			if (installed || !_uxChangedWhileRebuilding)
				return;

			_uxChangedWhileRebuilding = false;
			PreviewLog.Info("UX changed, recompiling");
			requests.OnNext(NewRequest());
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

		GenerateBytecode NewRequest()
		{
			var project = Project.Load(_projectPath);
			var files = project.UXFiles
				.Select(f => Path.Combine(project.RootDirectory, f.NativePath))
				.Select(path => new UxFileContents { Path = path, Contents = File.ReadAllText(path) })
				.ToImmutableList();

			return new GenerateBytecode(Guid.NewGuid(), files);
		}
	}
}
