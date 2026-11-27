using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
	public class ProjectChangesTests
	{
		[Theory]
		[InlineData("/app/Native/Vibrate.uno")]
		[InlineData("/app/Android/Vibrator.java")]
		[InlineData("/app/iOS/Haptics.mm")]
		[InlineData("/app/iOS/Haptics.h")]
		[InlineData("/app/App.unoproj")]
		[InlineData("/app/Native/Vibrate.UNO")]
		public void CodeNeedsARebuild(string path)
		{
			Assert.True(ProjectChanges.IsCode(path));
		}

		[Theory]
		[InlineData("/app/MainView.ux")]
		[InlineData("/app/main.js")]
		[InlineData("/app/Assets/logo.png")]
		public void UxScriptsAndAssetsDoNot(string path)
		{
			Assert.False(ProjectChanges.IsCode(path));
		}

		[Theory]
		[InlineData("/app/MainView.ux")]
		[InlineData("/app/MainView.UX")]
		[InlineData("/app/App.Unoproj")]
		public void UxIsMarkupWhateverItsCase(string path)
		{
			Assert.True(ProjectChanges.IsMarkup(path));
		}

		[Theory]
		[InlineData("/app/build", false)]
		[InlineData("/app/build/preview/android/app.apk", false)]
		[InlineData("/app/node_modules/@fuse-open/uno/x.uno", false)]
		[InlineData("/app/Pages/node_modules/x.js", false)]
		[InlineData("/app/.git/index", false)]
		[InlineData("/app/Pages/.cache/x.ux", false)]
		[InlineData("/app/Build/x.ux", true)]
		[InlineData("/app/Node_Modules/x.js", true)]
		[InlineData("/app", false)]
		public void BuildOutputAndHiddenFoldersAreExcluded(string path, bool ignoreCase)
		{
			Assert.True(ProjectChanges.IsExcluded("/app", path, ignoreCase));
		}

		[Theory]
		[InlineData("/app/MainView.ux", false)]
		[InlineData("/app/Pages/Home.ux", false)]
		[InlineData("/app/Pages/build/x.ux", false)]
		[InlineData("/app/builder/x.ux", false)]
		[InlineData("/app/Build/x.ux", false)]
		[InlineData("/app/Assets/logo.png", true)]
		public void SourcesAreNot(string path, bool ignoreCase)
		{
			Assert.False(ProjectChanges.IsExcluded("/app", path, ignoreCase));
		}

		[Fact]
		public void InotifyLimitsGetAHint()
		{
			var watches = ProjectChanges.InotifyLimitHint(new IOException(
				"The configured user limit (8192) on the number of inotify watches has been reached, or the operating system failed to allocate a required resource."));
			Assert.Contains("fs.inotify.max_user_watches", watches);

			var instances = ProjectChanges.InotifyLimitHint(new IOException(
				"The configured user limit (128) on the number of inotify instances has been reached, or the per-process limit on the number of open file descriptors has been reached."));
			Assert.Contains("fs.inotify.max_user_instances", instances);

			Assert.Null(ProjectChanges.InotifyLimitHint(new InternalBufferOverflowException("Too many changes at once in directory:/app.")));
		}

		[Fact]
		public void SourceFilesSkipExcludedFolders()
		{
			using (var project = new TempProject())
			{
				project.Write("MainView.ux");
				project.Write("Pages/Nested/Home.ux");
				project.Write("build/preview/out.ux");
				project.Write("node_modules/pkg/index.js");
				project.Write(".git/HEAD");

				var files = ProjectChanges.SourceFiles(project.Dir, project.Dir, false)
					.Select(project.Relative).OrderBy(f => f).ToList();

				Assert.Equal(new[] { "MainView.ux", "Pages/Nested/Home.ux" }, files);
			}
		}

		[Fact]
		public void SavesInSourceFoldersAreReportedAndBuildOutputIsNot()
		{
			using (var project = new TempProject())
			{
				project.Write("Pages/Nested/Old.ux");
				project.Write("build/old.txt");
				project.Write("node_modules/pkg/index.js");

				var seen = new ConcurrentQueue<string>();
				using (ProjectChanges.Watch(project.Dir).Subscribe(paths =>
				{
					foreach (var path in paths)
						seen.Enqueue(project.Relative(path));
				}))
				{
					WatcherStartup();
					project.Write("build/preview/MainView.ux");
					project.Write("node_modules/pkg/index.js");
					project.Write("Pages/Nested/Home.ux");
					project.Write("MainView.ux");

					Assert.True(WaitFor(() => seen.Contains("Pages/Nested/Home.ux") && seen.Contains("MainView.ux")),
						"Reported: " + string.Join(", ", seen));
					Thread.Sleep(500);
					Assert.DoesNotContain(seen, path => path.StartsWith("build") || path.StartsWith("node_modules"));
					Assert.DoesNotContain("Pages", seen);
				}
			}
		}

		[Fact]
		public void NewTopLevelFoldersAreWatched()
		{
			using (var project = new TempProject())
			{
				project.Write("MainView.ux");

				using (var watcher = new ProjectWatcher(project.Dir, false, false))
				{
					var seen = new ConcurrentQueue<string>();
					using (watcher.Paths.Subscribe(path => seen.Enqueue(project.Relative(path))))
					{
						WatcherStartup();
						Directory.CreateDirectory(Path.Combine(project.Dir, "Pages"));
						Directory.CreateDirectory(Path.Combine(project.Dir, "build"));
						Assert.True(WaitFor(() => watcher.WatchedFolders.Any(f => Path.GetFileName(f) == "Pages")));

						project.Write("Pages/Nested/Home.ux");
						project.Write("build/out.ux");
						Assert.True(WaitFor(() => seen.Contains("Pages/Nested/Home.ux")), "Reported: " + string.Join(", ", seen));
						Assert.DoesNotContain(watcher.WatchedFolders, f => Path.GetFileName(f) == "build");
						Assert.DoesNotContain(seen, path => path.StartsWith("build"));

						Directory.Delete(Path.Combine(project.Dir, "Pages"), true);
						Assert.True(WaitFor(() => watcher.WatchedFolders.Count == 0));
					}
				}
			}
		}

		[Fact]
		public void ARescanReportsOnlySourcesWrittenSinceTheyWereSeen()
		{
			using (var project = new TempProject())
			{
				project.Write("MainView.ux");
				project.Write("Pages/Home.ux");
				project.Write("build/out.ux");

				using (var watcher = new ProjectWatcher(project.Dir, false, false))
				{
					var seen = new ConcurrentQueue<string>();
					using (watcher.Paths.Subscribe(path => seen.Enqueue(project.Relative(path))))
					{
						watcher.Rescan();
						Assert.Empty(seen);

						var home = Path.Combine(project.Dir, "Pages", "Home.ux");
						File.SetLastWriteTimeUtc(home, DateTime.UtcNow.AddMinutes(1));
						File.SetLastWriteTimeUtc(Path.Combine(project.Dir, "build", "out.ux"), DateTime.UtcNow.AddMinutes(1));
						watcher.Rescan();

						Assert.Contains("Pages/Home.ux", seen);
						Assert.DoesNotContain("MainView.ux", seen);
						Assert.DoesNotContain(seen, path => path.StartsWith("build"));
					}
				}
			}
		}

		// FSEvents on macOS starts delivering a moment after the watcher is enabled.
		static void WatcherStartup() => Thread.Sleep(500);

		static bool WaitFor(Func<bool> condition)
		{
			var deadline = DateTime.UtcNow.AddSeconds(10);
			while (DateTime.UtcNow < deadline)
			{
				if (condition())
					return true;
				Thread.Sleep(50);
			}
			return condition();
		}

		// A project folder in the temp directory, with its real path, since macOS reports
		// /var/folders/... as /private/var/folders/...
		sealed class TempProject : IDisposable
		{
			public readonly string Dir;

			public TempProject()
			{
				var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "fuse-preview-tests-" + Guid.NewGuid().ToString("N")));
				Dir = RealPath(dir.FullName);
			}

			public void Write(string relative)
			{
				var path = Path.Combine(Dir, relative);
				Directory.CreateDirectory(Path.GetDirectoryName(path));
				File.WriteAllText(path, "<App />");
			}

			public string Relative(string path) => Path.GetRelativePath(Dir, path).Replace('\\', '/');

			static string RealPath(string path)
			{
				var parts = new List<string>();
				var current = new DirectoryInfo(path);
				while (current.Parent != null)
				{
					var target = current.ResolveLinkTarget(true);
					if (target != null)
						return Path.Combine(new[] { RealPath(target.FullName) }.Concat(Enumerable.Reverse(parts)).ToArray());
					parts.Add(current.Name);
					current = current.Parent;
				}
				return path;
			}

			public void Dispose()
			{
				try
				{
					Directory.Delete(Dir, true);
				}
				catch (IOException)
				{
				}
			}
		}
	}
}
