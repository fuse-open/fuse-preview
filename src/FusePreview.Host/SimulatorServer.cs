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

namespace Fuse.Preview
{
	// Hosts the preview: builds the project for each target (TargetBuilds), and serves every
	// preview app that connects (AppSession) the UX compiled against the first build that
	// succeeds, over the simulator protocol (type, byte count, payload).
	public class SimulatorServer : IDisposable
	{
		readonly TcpListener _listener;
		readonly PreviewConnection _connection;
		readonly string _projectPath;
		readonly TargetBuilds _builds;
		readonly Reifier _reifier;
		readonly AppOutput _output;
		readonly CodeRebuilds _rebuilds;
		readonly IObservable<IList<string>> _changes;
		readonly IDisposable _watching;
		readonly List<AppSession> _sessions = new List<AppSession>();
		volatile bool _running = true;

		/// <param name="onBuilt">Called with each target and the app built for it.</param>
		/// <param name="rebuild">Whether to rebuild the app when its code changes.</param>
		public SimulatorServer(PreviewConnection connection, string projectPath, string unoVersion,
			IReadOnlyList<string> targets, Action<string, string> onBuilt, IReadOnlyList<string> defines = null,
			bool rebuild = true)
		{
			_connection = connection;
			_projectPath = projectPath;
			_builds = new TargetBuilds(projectPath, unoVersion, targets, connection, defines, onBuilt);
			_reifier = new Reifier(_builds.UxBuild);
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
			new Thread(AcceptLoop) { IsBackground = true }.Start();
			PreviewLog.Debug("Simulator host listening on " + connection.ListenAddress + ":" + connection.HostPort);

			_builds.Start();
		}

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
			var session = new AppSession(client, _connection, _projectPath, _builds, _reifier, _output, _changes, _rebuilds);
			try
			{
				session.Run(() => _running, () => { lock (_sessions) _sessions.Add(session); });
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
			}
		}

		public void Dispose()
		{
			_running = false;
			_listener.Stop();
			_watching.Dispose();
			_rebuilds.Dispose();
			_builds.Dispose();
		}
	}
}
