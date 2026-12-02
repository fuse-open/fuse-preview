using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;
using Outracks;
using Outracks.Simulator;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// Hosts the preview: builds the project for each target (TargetBuilds), and serves every
	// preview app that connects (AppSession) the UX compiled against the first build that
	// succeeds, over the simulator protocol (type, byte count, payload). Also keeps design mode
	// and the highlight for every app, set from the terminal or by a control tool.
	public class SimulatorServer : IDisposable, IDesignState, IDashboardHost
	{
		readonly TcpListener _listener;
		readonly PreviewConnection _connection;
		readonly string _projectPath;
		readonly string _projectDirectory;
		readonly TargetBuilds _builds;
		readonly UxCompiler _compiler = new UxCompiler();
		readonly AppOutput _output;
		readonly PreviewEvents _events;
		readonly CodeRebuilds _rebuilds;
		readonly IObservable<IList<string>> _changes;
		readonly IDisposable _watching;
		readonly List<AppSession> _sessions = new List<AppSession>();
		readonly string _hostFile;
		volatile bool _running = true;

		// Held while design mode or the highlight changes and is sent, and while an app joins,
		// so every app gets each change once and in order. Sending only queues the message
		// (AppSession.Send), so an app that stopped reading does not hold it.
		readonly object _designLock = new object();
		bool _designMode;
		// The debugging aids that are on.
		readonly HashSet<string> _tools = new HashSet<string>();
		Highlight _highlight = new Highlight("", 0);

		/// <param name="onBuilt">Called with each target and the app built for it.</param>
		/// <param name="rebuild">Whether to rebuild the app when its code changes.</param>
		/// <param name="nativeBuild">False to only compile, for apps that are installed already.</param>
		public SimulatorServer(PreviewConnection connection, string projectPath,
			IReadOnlyList<string> targets, Action<string, string> onBuilt, IReadOnlyList<string> defines = null,
			bool rebuild = true, bool nativeBuild = true)
		{
			_connection = connection;
			_projectPath = projectPath;
			_projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath));
			_events = new PreviewEvents(projectPath);
			_builds = new TargetBuilds(projectPath, targets, connection, defines, onBuilt, _events, nativeBuild);
			_output = new AppOutput(projectPath);
			_rebuilds = new CodeRebuilds(_builds, _output, projectPath, m => Broadcast(m));

			// One watcher for the whole preview. Code changes are seen first, so the apps do not
			// compile UX that may need the new code against the build they have.
			var changes = ProjectChanges.Watch(Path.GetDirectoryName(projectPath)).Publish();
			if (rebuild)
				changes.Subscribe(OnChanged);
			_changes = changes;
			_watching = changes.Connect();

			_listener = new TcpListener(connection.ListenAddress, connection.HostPort);
			_listener.Start();
			PreviewLog.Debug("Simulator host listening on " + connection.ListenAddress + ":" + connection.HostPort);
			_hostFile = PreviewConnection.HostFileFor(projectPath);
			WriteHostFile();
			Dashboard = new Dashboard(connection.HostPort + 1, this, PreviewProject.Title(projectPath),
				LibraryHooks.Find(_projectDirectory).Select(h => h.Define));
			// Only now, as every app is reported to the dashboard.
			new Thread(AcceptLoop) { IsBackground = true }.Start();

			_builds.Start();
		}

		public Dashboard Dashboard { get; }

		// Completes when every target has been built or given up on: true if all succeeded.
		public Task<bool> AllBuilt => _builds.AllBuilt;

		// Rebuilds the app and installs it again, as when its code changes.
		public void Rebuild() => _rebuilds.Request(new string[0]);

		void OnChanged(IList<string> paths)
		{
			var code = paths.Where(ProjectChanges.IsCode).ToList();
			if (code.Count > 0)
				_rebuilds.Request(code);
			else if (_rebuilds.IsRebuilding && paths.Any(ProjectChanges.IsMarkup))
				PreviewLog.Info("UX changed; it is compiled once the app is rebuilt");
		}

		public bool DesignMode
		{
			get { lock (_designLock) return _designMode; }
		}

		// In design mode the apps ignore touches and outline what the highlight points at. Apps
		// keep their last highlight across reconnects, so they are sent the current one, even a
		// clear, whenever design mode turns on or they join in design mode.
		public int SetDesignMode(bool on)
		{
			lock (_designLock)
			{
				_designMode = on;
				var apps = Broadcast(new PreviewCommand(on ? PreviewCommand.DesignOn : PreviewCommand.DesignOff));
				if (on)
					Broadcast(_highlight);
				return apps;
			}
		}

		// Debugging aids stay on for apps that connect later.
		public int SetTool(string tool, bool on)
		{
			lock (_designLock)
			{
				if (on)
					_tools.Add(tool);
				else
					_tools.Remove(tool);
				return Broadcast(new PreviewCommand(tool + (on ? PreviewCommand.OnSuffix : PreviewCommand.OffSuffix)));
			}
		}

		public bool ToggleTool(string tool, out int apps)
		{
			lock (_designLock)
			{
				var on = !_tools.Contains(tool);
				apps = SetTool(tool, on);
				return on;
			}
		}

		// Turns design mode on if it is off and off if it is on; returns whether it is now on.
		public bool ToggleDesignMode(out int apps)
		{
			lock (_designLock)
			{
				apps = SetDesignMode(!_designMode);
				return _designMode;
			}
		}

		// The apps keep the highlight and show it again after a reload; out of design mode they
		// get it when design mode turns on.
		public int SetHighlight(Highlight highlight)
		{
			lock (_designLock)
			{
				_highlight = highlight;
				if (_designMode)
					return Broadcast(highlight);
				lock (_sessions)
					return _sessions.Count;
			}
		}

		// An element tapped in an app in design mode: every app outlines it, and the editors
		// that subscribed show its line. file is its SourceFileName.
		void ShowElement(AppSession app, ElementSelected selected)
		{
			var element = Highlight(selected.File, selected.Line);
			PreviewLog.Info("Tapped " + selected.File + ":" + selected.Line + (element != null ? " (" + element.Name + ")" : ""));
			Reveal(selected.File, selected.Line);
			Dashboard.Selected(app, selected.File, selected.Line);
		}

		// Outlines in the apps (in design mode) what the UX line made; file as the elements name
		// it, relative to the project. The element of that line, if the file is there.
		UxElement Highlight(string file, int line)
		{
			var path = UxFilePath(file);
			var element = path != null ? UxElement.At(path, line) : null;
			SetHighlight(element != null
				? new Highlight(file, element.Line, element.Name, element.ClassEndLine)
				: new Highlight(file, line));
			return element;
		}

		// Shows the UX line in the editors that subscribed.
		void Reveal(string file, int line)
		{
			var path = UxFilePath(file);
			if (path != null)
				_events.ShowSource(path, line, UxElement.At(path, line)?.Name);
		}

		// The full path of a file the elements name, if it is in the project.
		string UxFilePath(string file)
		{
			var path = Path.GetFullPath(Path.Combine(_projectDirectory, file));
			return path.StartsWith(_projectDirectory + Path.DirectorySeparatorChar) && File.Exists(path) ? path : null;
		}

		string IDashboardHost.SetAttributes(string file, int line, IReadOnlyList<(string Name, string Value)> changes)
		{
			var path = UxFilePath(file);
			if (path == null || !path.EndsWith(".ux", StringComparison.OrdinalIgnoreCase))
				return file + " is not a UX file of this project, so it is not changed from here.";
			try
			{
				// As it was written: with a byte order mark if it had one.
				var bytes = File.ReadAllBytes(path);
				var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
				var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
				var changed = UxAttributes.Set(text, line, changes, out var error);
				if (changed == null)
					return file + ":" + line + ": " + error;
				if (changed != text)
					File.WriteAllText(path, changed, new UTF8Encoding(bom));
				return null;
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				return "Could not change " + file + ": " + e.Message;
			}
		}

		int IDashboardHost.SetMetrics(bool on) => SetTool(PreviewCommand.Metrics, on);

		void IDashboardHost.Highlight(string file, int line) => Highlight(file, line);

		void IDashboardHost.Reveal(string file, int line) => Reveal(file, line);

		(bool Succeeded, string Text) IDashboardHost.Ask(object app, string kind, string argument)
		{
			var answer = Ask(new AppQuery(0, kind, argument), app as AppSession);
			var text = answer.TryParse(DebugLog.MessageType, DebugLog.ReadDataFrom);
			if (text.HasValue)
				return (true, text.Value.Message);
			var error = answer.TryParse(Error.MessageType, Error.ReadDataFrom);
			return (false, error.HasValue ? error.Value.Exception.Message : "The app gave no answer.");
		}

		int _lastQueryId;

		IBinaryMessage Ask(AppQuery query) => Ask(query, null);

		// Passes a debugging tool's question to an app (the one that connected first, unless one
		// is named), and returns its answer as the tool gets it: a DebugLog with the text, or an
		// Error saying why not.
		IBinaryMessage Ask(AppQuery query, AppSession to)
		{
			AppSession app;
			lock (_sessions)
				app = to == null ? _sessions.FirstOrDefault() : _sessions.Contains(to) ? to : null;
			if (app == null)
				return PreviewControl.Failed(to == null
					? "No app is connected to this preview; start one, then try again."
					: "That app is no longer connected.");

			query = query.WithId(Interlocked.Increment(ref _lastQueryId));
			if (query.Kind == AppQuery.Inspect)
				query = query.WithArgument(SourceLocation(query.Argument));

			var answer = app.Ask(query);
			if (!answer.Wait(TimeSpan.FromSeconds(15)))
				return PreviewControl.Failed("The app did not answer within 15 seconds"
					+ (query.Kind == AppQuery.JavaScript ? "; the JavaScript may not have finished, or it may not have run." : "."));
			return answer.Result.Succeeded
				? new DebugLog("host", "host", answer.Result.Text)
				: PreviewControl.Failed(answer.Result.Text);
		}

		// A full path and line ("/app/Pages/Home.ux:12") as the elements name their file
		// ("Pages/Home.ux:12"); a tree path ("0/2/1") as it is.
		string SourceLocation(string argument)
		{
			var colon = argument.LastIndexOf(':');
			if (colon <= 0)
				return argument;
			var file = argument.Substring(0, colon);
			if (!Path.IsPathFullyQualified(file))
				return argument;
			var name = UxFiles.SourceFileName(_projectDirectory, Path.GetFullPath(file), UxFiles.IsWindows);
			return name + argument.Substring(colon);
		}

		void Join(AppSession session)
		{
			lock (_designLock)
			{
				lock (_sessions)
					_sessions.Add(session);

				if (_designMode)
				{
					session.Send(new PreviewCommand(PreviewCommand.DesignOn));
					session.Send(_highlight);
				}
				foreach (var tool in _tools)
					session.Send(new PreviewCommand(tool + PreviewCommand.OnSuffix));
			}
		}

		// Sends a message to every connected app; returns how many there are.
		public int Broadcast(IBinaryMessage message)
		{
			AppSession[] sessions;
			lock (_sessions)
				sessions = _sessions.ToArray();

			foreach (var session in sessions)
				session.Send(message);

			return sessions.Length;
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
			var session = new AppSession(client, _connection, _projectPath, _builds, _compiler, _output, _changes, _rebuilds, this,
				_events, ShowElement, Ask, Dashboard.Report);
			try
			{
				session.Run(() => _running, () => Join(session));
			}
			catch (Exception e)
			{
				// Apps try every address they were given and drop the ones they do not use, so a
				// client may be gone before it is greeted; that must not take the host down.
				PreviewLog.Debug("Preview client dropped: " + (e.InnerException ?? e).Message);
			}
			finally
			{
				lock (_sessions)
					_sessions.Remove(session);
				Dashboard.Disconnected(session);
			}
		}

		string HostFileText => _connection.HostPort.ToString(System.Globalization.CultureInfo.InvariantCulture);

		// Tools find the running preview by this file; see PreviewConnection.HostFileFor.
		void WriteHostFile()
		{
			try
			{
				Directory.CreateDirectory(Path.GetDirectoryName(_hostFile));
				File.WriteAllText(_hostFile, HostFileText);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				PreviewLog.Debug("Could not write " + _hostFile + ": " + e.Message);
			}
		}

		// Unless a preview of the same project on another port has written it since.
		void DeleteHostFile()
		{
			try
			{
				if (File.ReadAllText(_hostFile).Trim() == HostFileText)
					File.Delete(_hostFile);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
		}

		public void Dispose()
		{
			DeleteHostFile();
			Dashboard.Dispose();
			_running = false;
			_listener.Stop();
			_watching.Dispose();
			_rebuilds.Dispose();
			_builds.Dispose();
			_compiler.Dispose();
		}
	}
}
