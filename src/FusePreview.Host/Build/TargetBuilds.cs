using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using Outracks;
using Outracks.Simulator;
using Outracks.Simulator.Parser;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// Builds the preview app for each target, one after the other in the order given, so the
	// first app is ready as soon as possible; each app is installed while the next one builds.
	sealed class TargetBuilds : IAppBuilds, IDisposable
	{
		// One build serves every target that installs the same app: android and android-emu.
		sealed class TargetBuild
		{
			public string Name;
			public List<string> Targets;
			public UnoBuild Uno;
			public string OutputDir;
			public bool Locked;
		}

		readonly string _projectPath;
		readonly IReadOnlyList<string> _defines;
		readonly Action<string, string> _onBuilt;
		readonly PreviewEvents _events;
		readonly bool _nativeBuild;
		readonly IReadOnlyList<TargetBuild> _builds;
		readonly List<LockFile> _locks = new List<LockFile>();
		readonly ReplaySubject<Optional<ProjectBuild>> _uxBuild = new ReplaySubject<Optional<ProjectBuild>>(1);
		readonly TaskCompletionSource<bool> _allBuilt = new TaskCompletionSource<bool>();
		volatile bool _hasUxBuild;
		volatile bool _running = true;

		/// <param name="onBuilt">Called with each target and the app built for it.</param>
		/// <param name="events">Gets each build's problems, for editors; may be null.</param>
		/// <param name="nativeBuild">False to only compile the project, leaving out the app.</param>
		public TargetBuilds(string projectPath, IReadOnlyList<string> targets,
			PreviewConnection connection, IReadOnlyList<string> defines, Action<string, string> onBuilt,
			PreviewEvents events = null, bool nativeBuild = true)
		{
			_projectPath = projectPath;
			_defines = defines ?? new string[0];
			_onBuilt = onBuilt;
			_events = events;
			_nativeBuild = nativeBuild;

			var previewDir = Path.Combine(Path.GetDirectoryName(projectPath), "build", "preview");
			_builds = targets
				.GroupBy(PreviewRunner.BuildName)
				.Select(g => new TargetBuild
				{
					Name = g.Key,
					Targets = g.ToList(),
					Uno = new UnoBuild(PreviewRunner.TargetFor(g.First()), connection, nativeBuild),
					// Windows locks loaded assemblies. Compile separately, then launch a
					// copy one level up only after every target has built successfully.
					OutputDir = PreviewRunner.IsDesktop(g.Key)
						? Path.Combine(previewDir, g.Key, "obj")
						: Path.Combine(previewDir, g.Key),
				})
				.ToList();
		}

		// The build the UX is compiled against: the first that succeeded, then the latest
		// rebuild. None when no build succeeded.
		public IObservable<Optional<ProjectBuild>> UxBuild => _uxBuild;

		// Completes when every target has been built or given up on: true if all succeeded.
		public Task<bool> AllBuilt => _allBuilt.Task;

		// Whether every build so far failed, so there is no app yet. Its UX and assets are built
		// into it too, so any file of the project may be the one that stops it.
		public bool NoneSucceeded => _allBuilt.Task.IsCompleted && !_hasUxBuild && _builds.Any(b => b.Locked);

		// The bundle files as they were when building started, which the apps have already.
		public IReadOnlyDictionary<string, string> BundleBaseline { get; private set; } = new Dictionary<string, string>();

		// Whether each app built is installed, or left for the user to install.
		public bool Launches => _onBuilt != null;

		public void Start()
		{
			new Thread(BuildAll) { IsBackground = true }.Start();
		}

		void BuildAll()
		{
			var allSucceeded = false;
			try
			{
				allSucceeded = BuildEach();
			}
			catch (Exception e)
			{
				PreviewLog.Error("Building failed: " + e.Message);
			}
			finally
			{
				if (!_hasUxBuild)
					_uxBuild.OnNext(Optional.None());

				_allBuilt.TrySetResult(allSucceeded);
			}
		}

		bool BuildEach()
		{
			BundleBaseline = PreviewAssets.SnapshotBundle(_projectPath, PreviewLog.Info);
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

				var result = Build(build, null);
				if (!result.HasValue)
				{
					PreviewLog.Error(several
						? build.Name + " build failed, not launching it."
						: "Build failed, not launching the preview app.");
					allSucceeded = false;
					continue;
				}

				PreviewLog.Info(several ? build.Name + " build succeeded" : "Build succeeded");

				// Publishing the build compiles the UX and sends it to apps already connected,
				// which must not hold up the next build.
				if (!_hasUxBuild)
				{
					_hasUxBuild = true;
					ThreadPool.QueueUserWorkItem(_ => _uxBuild.OnNext(result));
				}

				// Without the native build there is no app; the apps installed already are used.
				if (_nativeBuild && Install(build) == null)
					allSucceeded = false;
			}

			return allSucceeded;
		}

		// Builds every target again, into the same folders so only what changed is built again.
		// When every target builds, UX is compiled against the new build from then on and the
		// apps are installed again, which restarts them. When one does not, nothing changes, so
		// the apps keep running the build their UX is compiled against. Waits for the first
		// builds, and returns whether every target built; onIssue gets the build's issues, and
		// onAllBuilt is called before the apps are installed.
		public bool Rebuild(Action<BuildIssueDetected> onIssue, Action onAllBuilt)
		{
			AllBuilt.Wait();

			var builds = _builds.Where(b => b.Locked).ToList();
			ProjectBuild uxBuild = null;
			foreach (var build in builds)
			{
				if (!_running)
					return false;

				if (_builds.Count > 1)
					PreviewLog.Info("Building " + build.Name);

				var result = Build(build, onIssue);
				if (!result.HasValue)
					return false;
				uxBuild = uxBuild ?? result.Value;
			}

			if (uxBuild == null)
				return false;

			_hasUxBuild = true;
			_uxBuild.OnNext(uxBuild);
			onAllBuilt();

			if (_nativeBuild)
				foreach (var install in builds.SelectMany(b => Install(b) ?? new List<Thread>()).ToList())
					install.Join();

			return true;
		}

		// Starts installing the app built for each of the build's targets, and returns the
		// installs; null when the build left no app.
		List<Thread> Install(TargetBuild build)
		{
			var artifact = PreviewRunner.FindArtifact(build.OutputDir, build.Targets[0]);
			if (artifact == null)
			{
				PreviewLog.Error("The " + build.Name + " build left no app to install in " + build.OutputDir + ".");
				return null;
			}

			var installs = new List<Thread>();
			if (_onBuilt != null)
				foreach (var target in build.Targets)
				{
					// An exception on this thread would otherwise end the whole preview.
					var install = new Thread(() =>
					{
						try
						{
							_onBuilt(target, artifact);
						}
						catch (Exception e)
						{
							PreviewLog.Error("Installing on " + target + " failed: " + e.Message);
							PreviewLog.Debug(e.ToString());
						}
					}) { IsBackground = true };
					install.Start();
					installs.Add(install);
				}
			return installs;
		}

		// The build's problems replace those of its last build once it is done.
		Optional<ProjectBuild> Build(TargetBuild build, Action<BuildIssueDetected> onIssue)
		{
			var issues = new List<BuildIssueDetected>();
			var result = build.Uno.Build(_projectPath, _defines, build.OutputDir, issue =>
			{
				lock (issues)
					issues.Add(issue);
				onIssue?.Invoke(issue);
			});
			lock (issues)
				_events?.SetIssues("build " + build.Name, issues);
			return result;
		}

		// Two previews of the same project and target would build into the same directory.
		bool TryLock(TargetBuild build)
		{
			try
			{
				Directory.CreateDirectory(build.OutputDir);
				var lockFile = new LockFile(Path.Combine(build.OutputDir, ".lock"));
				lock (_locks)
					_locks.Add(lockFile);
				build.Locked = true;
				return true;
			}
			catch (IOException)
			{
				PreviewLog.Error("Another fuse-preview is already previewing " + build.Name + " for this project; skipping " + build.Name + ".");
				return false;
			}
		}

		public void Dispose()
		{
			_running = false;
			lock (_locks)
				foreach (var l in _locks)
					l.Dispose();
		}
	}
}
