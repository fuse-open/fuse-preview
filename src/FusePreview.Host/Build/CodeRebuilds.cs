using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading;
using Outracks;
using Outracks.Simulator;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// Rebuilds the app when code the UX cannot reload changes, e.g. a .uno file, and installs it
	// again, which restarts the apps. Files saved during a rebuild make one more rebuild once it
	// is done. The apps are told what is going on (AppRebuild), and so are apps that connect
	// meanwhile.
	sealed class CodeRebuilds : IDisposable
	{
		readonly TargetBuilds _builds;
		readonly AppOutput _output;
		readonly string _projectDir;
		readonly Action<IBinaryMessage> _broadcast;
		readonly Subject<bool> _ended = new Subject<bool>();
		readonly object _lock = new object();

		// The files changed since the last rebuild started, or null when there is none to do.
		List<string> _pending;
		bool _rebuilding;
		volatile bool _disposed;
		volatile AppRebuild _status;

		public CodeRebuilds(TargetBuilds builds, AppOutput output, string projectPath, Action<IBinaryMessage> broadcast)
		{
			_builds = builds;
			_output = output;
			_projectDir = Path.GetDirectoryName(projectPath);
			_broadcast = broadcast;
		}

		// True from the moment code changes until the apps run the new build, or the build failed.
		// UX compiled meanwhile could use code the running apps do not have yet.
		public bool IsRebuilding
		{
			get { lock (_lock) return _rebuilding || _pending != null; }
		}

		// What the apps were last told: Building, or Failed until the next rebuild. Null otherwise.
		public AppRebuild Status => _status;

		// After the last rebuild in a row: true if the apps were installed again with it.
		public IObservable<bool> Ended => _ended;

		// Rebuilds because these files changed; with none, because the user asked to.
		public void Request(IEnumerable<string> files)
		{
			lock (_lock)
			{
				if (_disposed)
					return;

				_pending = _pending ?? new List<string>();
				_pending.AddRange(files.Where(f => !_pending.Contains(f)));

				if (_rebuilding)
					return;
				_rebuilding = true;
			}

			new Thread(RebuildWhilePending) { IsBackground = true }.Start();
		}

		void RebuildWhilePending()
		{
			var succeeded = false;
			while (true)
			{
				List<string> files;
				lock (_lock)
				{
					files = _pending;
					_pending = null;
					if (files == null || _disposed)
					{
						_rebuilding = false;
						break;
					}
				}

				try
				{
					succeeded = Rebuild(files);
				}
				catch (Exception e)
				{
					PreviewLog.Error("Rebuilding failed: " + e.Message);
					succeeded = false;
				}
			}

			if (!_disposed)
				_ended.OnNext(succeeded);
		}

		bool Rebuild(List<string> files)
		{
			var names = files.Select(f => Path.GetRelativePath(_projectDir, f)).ToArray();
			PreviewLog.Info(names.Length == 0
				? "Rebuilding the app"
				: string.Join(", ", names) + " changed, rebuilding the app");
			Tell(new AppRebuild(AppRebuild.Building, names));

			var errors = new List<string>();
			var built = _builds.Rebuild(issue =>
			{
				if (issue.Severity == BuildIssueType.Error || issue.Severity == BuildIssueType.FatalError)
					lock (errors)
						errors.Add(_output.FormatIssue(issue));
			},
			// The apps that connect from now on run the new build.
			() =>
			{
				PreviewLog.Info(_builds.Launches
					? "Rebuilt the app, installing it again"
					: "Rebuilt the app; install it again to run the new code");
				Tell(new AppRebuild(AppRebuild.Done, new string[0]));
			});

			if (_disposed)
				return false;

			if (!built)
			{
				var lines = errors.Distinct().ToArray();
				PreviewLog.Error("The app did not build, so the apps keep running the previous build. Fix the code and save to try again.");
				Tell(new AppRebuild(AppRebuild.Failed, lines.Length > 0
					? lines
					: new[] { "The build failed; the fuse-preview terminal says why." }));
				return false;
			}

			return true;
		}

		void Tell(AppRebuild status)
		{
			_status = status.State == AppRebuild.Done ? null : status;
			_broadcast(status);
		}

		public void Dispose()
		{
			lock (_lock)
				_disposed = true;
		}
	}
}
