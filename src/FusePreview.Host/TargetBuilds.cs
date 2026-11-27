using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;
using Outracks;
using Outracks.IO;
using Outracks.Simulator;
using Outracks.Simulator.Parser;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// Builds the preview app for each target, one after the other in the order given, so the
	// first app is ready as soon as possible; each app is installed while the next one builds.
	sealed class TargetBuilds : IDisposable
	{
		// One build serves every target that installs the same app: android and android-emu.
		sealed class TargetBuild
		{
			public string Name;
			public List<string> Targets;
			public Builder Builder;
			public string OutputDir;
			public bool Locked;
		}

		readonly string _projectPath;
		readonly ImmutableList<string> _defines;
		readonly Action<string, string> _onBuilt;
		readonly IReadOnlyList<TargetBuild> _builds;
		readonly List<LockFile> _locks = new List<LockFile>();
		readonly ReplaySubject<Optional<ProjectBuild>> _uxBuild = new ReplaySubject<Optional<ProjectBuild>>(1);
		readonly TaskCompletionSource<bool> _allBuilt = new TaskCompletionSource<bool>();
		volatile bool _hasUxBuild;
		volatile bool _running = true;

		/// <param name="onBuilt">Called with each target and the app built for it.</param>
		public TargetBuilds(string projectPath, string unoVersion, IReadOnlyList<string> targets,
			PreviewConnection connection, IReadOnlyList<string> defines, Action<string, string> onBuilt)
		{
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
		}

		// The first build that succeeds, which the UX is compiled against; None when no build
		// succeeded, so apps that connect are told to rebuild instead of getting nothing.
		public IObservable<Optional<ProjectBuild>> UxBuild => _uxBuild;

		// Completes when every target has been built or given up on: true if all succeeded.
		public Task<bool> AllBuilt => _allBuilt.Task;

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

				var artifact = PreviewRunner.FindArtifact(build.OutputDir, build.Targets[0]);
				if (artifact == null)
				{
					PreviewLog.Error("The " + build.Name + " build left no app to install in " + build.OutputDir + ".");
					allSucceeded = false;
					continue;
				}

				if (_onBuilt != null)
					foreach (var target in build.Targets)
						new Thread(() => _onBuilt(target, artifact)) { IsBackground = true }.Start();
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

			var results = new List<Tuple<TargetBuild, ProjectBuild>>();
			foreach (var build in _builds.Where(b => b.Locked))
			{
				if (!_running)
					return false;

				if (_builds.Count > 1)
					PreviewLog.Info("Building " + build.Name);

				var result = Build(build, onIssue);
				if (!result.HasValue)
					return false;
				results.Add(Tuple.Create(build, result.Value));
			}

			if (results.Count == 0)
				return false;

			_hasUxBuild = true;
			_uxBuild.OnNext(results[0].Item2);
			onAllBuilt();

			if (_onBuilt == null)
				return true;

			var launches = new List<Thread>();
			foreach (var built in results)
			{
				var artifact = PreviewRunner.FindArtifact(built.Item1.OutputDir, built.Item1.Targets[0]);
				if (artifact == null)
				{
					PreviewLog.Error("The " + built.Item1.Name + " build left no app to install in " + built.Item1.OutputDir + ".");
					continue;
				}

				foreach (var target in built.Item1.Targets)
				{
					var launch = new Thread(() => _onBuilt(target, artifact)) { IsBackground = true };
					launch.Start();
					launches.Add(launch);
				}
			}

			foreach (var launch in launches)
				launch.Join();

			return true;
		}

		Optional<ProjectBuild> Build(TargetBuild build, Action<BuildIssueDetected> onIssue)
		{
			using (var ended = new ManualResetEventSlim())
			using (build.Builder
				.Build(Observable.Return(new BuildProject(_projectPath, _defines, false, false, build.OutputDir)))
				.Subscribe(m =>
				{
					// Show the build output as uno writes it; issues are part of that output.
					if (m is BuildLogged logged && logged.Text.Trim().Length > 0)
						PreviewLog.Info(logged.Text.TrimEnd());

					if (m is BuildIssueDetected issue && onIssue != null)
						onIssue(issue);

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
