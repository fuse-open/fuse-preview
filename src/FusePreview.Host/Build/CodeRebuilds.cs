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
	// What CodeRebuilds needs to know of the builds (TargetBuilds).
	interface IAppBuilds
	{
		bool NoneSucceeded { get; }
		bool Launches { get; }
		bool Rebuild(Action<BuildIssueDetected> onIssue, Action onAllBuilt);
	}

	// Rebuilds the app when code the UX cannot reload changes, e.g. a .uno file, and installs it
	// again, which restarts the apps. Files saved during a rebuild make one more rebuild once it
	// is done. The apps are told what is going on (AppRebuild), and so are apps that connect
	// meanwhile.
	sealed class CodeRebuilds : IDisposable
	{
		readonly IAppBuilds _builds;
		readonly AppOutput _output;
		readonly string _projectDir;
		readonly Action<IBinaryMessage> _broadcast;
		readonly Subject<bool> _ended = new Subject<bool>();
		readonly object _lock = new object();

		// The files changed since the last rebuild started, or null when there is none to do.
		List<string> _pending;
		// Whether the user asked for the pending one, so that it is done whatever has changed.
		bool _asked;
		bool _rebuilding;
		// Whether the last rebuild failed for UX, which is built into the app too, e.g. for a class
		// whose file was not there yet.
		bool _failedForUx;
		volatile bool _disposed;
		volatile AppRebuild _status;

		public CodeRebuilds(IAppBuilds builds, AppOutput output, string projectPath, Action<IBinaryMessage> broadcast)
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

		// Whether any saved file may be the fix for the last build, or for the one running, and not
		// only code.
		public bool AnyFileCounts
		{
			get { lock (_lock) return _rebuilding || _failedForUx || _builds.NoneSucceeded; }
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
				_asked |= !files.Any();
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
					// Saved during a build that did not need them: the apps get them without another.
					if (!_asked && !_failedForUx && !_builds.NoneSucceeded && files != null && !files.Any(ProjectChanges.IsCode))
						files = null;
					_asked = false;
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
			var inUx = false;
			var built = _builds.Rebuild(issue =>
			{
				if (issue.Severity == BuildIssueType.Error || issue.Severity == BuildIssueType.FatalError)
					lock (errors)
					{
						errors.Add(_output.FormatIssue(issue));
						inUx |= issue.Source.HasValue && IsFromUx(issue.Source.Value.File);
					}
			},
			// The apps that connect from now on run the new build.
			() =>
			{
				PreviewLog.Info(_builds.Launches
					? "Rebuilt the app, installing it again"
					: "Rebuilt the app; install it again to run the new code");
				Tell(new AppRebuild(AppRebuild.Done, new string[0]));
			});

			lock (_lock)
				_failedForUx = !built && inUx;

			if (_disposed)
				return false;

			if (!built)
			{
				var lines = errors.Distinct().ToArray();
				PreviewLog.Error(_builds.NoneSucceeded
					? "The app did not build. Fix it and save to try again."
					: "The app did not build, so the apps keep running the previous build. Fix it and save to try again.");
				Tell(new AppRebuild(AppRebuild.Failed, lines.Length > 0
					? lines
					: new[] { "The build failed; the fuse-preview terminal says why." }));
				return false;
			}

			return true;
		}

		// Some mistakes in UX, e.g. a handler that is not there, only show in the code made of it.
		static bool IsFromUx(string file)
			=> ProjectChanges.IsUx(file) || file.EndsWith(".g.uno", StringComparison.OrdinalIgnoreCase);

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
