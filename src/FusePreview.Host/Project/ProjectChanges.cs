using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Reactive.Subjects;
using System.Threading;
using System.Threading.Tasks;

namespace Fuse.Preview
{
	// The files saved in a project, leaving out build output and hidden folders. Editors write a
	// file in several steps, so each file is reported once it has settled, and files saved
	// together come together; a file that keeps changing does not hold back the others.
	static class ProjectChanges
	{
		// Never fails: a watcher that cannot be started is reported, and the preview goes on
		// without hot reload rather than ending, or silently losing every later change.
		public static IObservable<IList<string>> Watch(string projectDir)
		{
			return Observable.Using(
				() => new ProjectWatcher(Path.GetFullPath(projectDir), OperatingSystem.IsWindows(), OperatingSystem.IsLinux()),
				watcher => watcher.Paths
					.GroupBy(path => path, watcher.PathComparer)
					.SelectMany(writes => writes.Throttle(TimeSpan.FromMilliseconds(300)))
					.Buffer(TimeSpan.FromMilliseconds(100))
					.Where(paths => paths.Count > 0))
				.Catch((Exception e) =>
				{
					PreviewLog.Error(InotifyLimitHint(e) ?? ("Watching the project for changes failed: " + e.Message));
					return Observable.Never<IList<string>>();
				});
		}

		// .ux files and the .unoproj, which need the UX compiled again; other files are assets.
		public static bool IsMarkup(string path)
		{
			return IsUx(path) || string.Equals(Path.GetExtension(path), ".unoproj", StringComparison.OrdinalIgnoreCase);
		}

		public static bool IsUx(string path)
		{
			return string.Equals(Path.GetExtension(path), ".ux", StringComparison.OrdinalIgnoreCase);
		}

		static readonly string[] CodeExtensions =
		{
			".uno", ".unoproj", ".java", ".kt", ".m", ".mm", ".h", ".hpp", ".c", ".cc", ".cpp", ".swift",
		};

		// Code built into the app, which only a rebuild brings in: Uno, the native code it
		// includes, and the .unoproj, which says what the app is built from.
		public static bool IsCode(string path)
		{
			return CodeExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
		}

		// The build directory (and the folder itself, whose own change events Windows reports
		// while it fills), node_modules and hidden folders such as .git and .uno: nothing in them
		// is the app's source. Windows file names ignore case, so "Build" is the build directory there.
		internal static bool IsExcluded(string projectDir, string path, bool ignoreCase)
		{
			var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
			var parts = Path.GetRelativePath(projectDir, path).Replace('\\', '/').Split('/');
			return string.Equals(parts[0], "build", comparison)
				|| parts.Any(part => part.StartsWith(".") || string.Equals(part, "node_modules", comparison));
		}

		// The files under dir that are not excluded, without descending into excluded folders or
		// following links to folders, which could lead in circles.
		internal static IEnumerable<string> SourceFiles(string projectDir, string dir, bool ignoreCase)
		{
			var pending = new Stack<string>();
			pending.Push(dir);
			while (pending.Count > 0)
			{
				FileSystemInfo[] entries;
				try
				{
					entries = new DirectoryInfo(pending.Pop()).GetFileSystemInfos();
				}
				catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
				{
					continue;
				}

				foreach (var entry in entries)
				{
					if (IsExcluded(projectDir, entry.FullName, ignoreCase))
						continue;
					if (entry is FileInfo)
						yield return entry.FullName;
					else if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
						pending.Push(entry.FullName);
				}
			}
		}

		// What to tell the user when a watcher failed because of a Linux inotify limit, or null
		// for any other failure. .NET reports these as IOExceptions naming the limit.
		internal static string InotifyLimitHint(Exception e)
		{
			if (!(e is IOException) || e.Message.IndexOf("inotify", StringComparison.OrdinalIgnoreCase) < 0)
				return null;

			var limit = e.Message.IndexOf("instances", StringComparison.OrdinalIgnoreCase) >= 0 ? "instances" : "watches";
			var setting = limit == "instances" ? "fs.inotify.max_user_instances=1024" : "fs.inotify.max_user_watches=524288";
			return "Hot reload may miss changes: the system's limit on inotify " + limit + " is reached. Raise it with:\n"
				+ "  echo " + setting + " | sudo tee -a /etc/sysctl.d/40-inotify.conf && sudo sysctl --system";
		}
	}

	// Watches a project without watching what it does not need to. node_modules and the build
	// directory hold thousands of folders: on Linux each watched folder takes one of a limited
	// number of inotify watches, and on Windows their events overflow the watcher's buffer. So the
	// project folder is watched on its own, and each other top-level folder recursively, including
	// ones created later. When a watcher loses events, the project is scanned again and the files
	// whose write time changed are reported, so a save made during a build is not lost.
	sealed class ProjectWatcher : IDisposable
	{
		// On Linux each watcher is an inotify instance, and a user gets only 128 of those; a
		// project with this many top-level folders is watched as one tree instead.
		const int MaxFolderWatchers = 32;

		// How often the project is scanned when the project folder itself cannot be watched.
		static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

		readonly string _projectDir;
		readonly bool _ignoreCase;
		readonly bool _isLinux;
		readonly bool _watchRootRecursively;
		readonly object _lock = new object();
		readonly Subject<string> _paths = new Subject<string>();
		readonly Dictionary<string, FileSystemWatcher> _folders;
		readonly Dictionary<string, DateTime> _writeTimes;
		readonly FileSystemWatcher _root;
		readonly Timer _poll;
		int _rescanRequested;
		int _reportedLimit;
		bool _disposed;

		public ProjectWatcher(string projectDir, bool ignoreCase, bool isLinux)
		{
			_projectDir = projectDir;
			_ignoreCase = ignoreCase;
			_isLinux = isLinux;
			PathComparer = ignoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
			_folders = new Dictionary<string, FileSystemWatcher>(PathComparer);
			_writeTimes = new Dictionary<string, DateTime>(PathComparer);

			foreach (var file in ProjectChanges.SourceFiles(projectDir, projectDir, ignoreCase))
				_writeTimes[file] = WriteTime(file);

			var folders = TopLevelFolders();
			_watchRootRecursively = folders.Count > MaxFolderWatchers;
			try
			{
				_root = Start(projectDir, _watchRootRecursively);
				_root.Created += OnRootCreated;
				_root.Renamed += OnRootRenamed;
				_root.Deleted += OnRootDeleted;
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
			{
				// Typically the Linux limit on inotify instances; scanning keeps hot reload working.
				var hint = _isLinux ? ProjectChanges.InotifyLimitHint(e) : null;
				if (hint != null)
					_reportedLimit = 1;
				PreviewLog.Error((hint ?? "Watching the project for changes failed: " + e.Message)
					+ "\nChecking for changes every " + PollInterval.TotalSeconds + " seconds instead.");
				_poll = new Timer(_ => Rescan(), null, PollInterval, PollInterval);
			}

			if (!_watchRootRecursively)
				foreach (var folder in folders)
					AddFolder(folder, false);
		}

		// The saved files, as they are seen: never build output, folders or excluded files.
		public IObservable<string> Paths => _paths;

		public StringComparer PathComparer { get; }

		internal IReadOnlyCollection<string> WatchedFolders
		{
			get
			{
				lock (_lock)
					return _folders.Keys.ToList();
			}
		}

		List<string> TopLevelFolders()
		{
			try
			{
				return Directory.GetDirectories(_projectDir).Where(dir => !IsExcluded(dir)).ToList();
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				return new List<string>();
			}
		}

		FileSystemWatcher Start(string path, bool recursive)
		{
			var watcher = new FileSystemWatcher(path)
			{
				IncludeSubdirectories = recursive,
				InternalBufferSize = 64 * 1024,
			};
			watcher.Changed += OnChanged;
			watcher.Created += OnCreated;
			watcher.Renamed += OnCreated;
			watcher.Error += OnError;
			try
			{
				watcher.EnableRaisingEvents = true;
			}
			catch
			{
				watcher.Dispose();
				throw;
			}
			return watcher;
		}

		void AddFolder(string folder, bool reportFiles)
		{
			if (_watchRootRecursively || IsExcluded(folder))
				return;

			lock (_lock)
				if (_disposed || _folders.ContainsKey(folder))
					return;

			FileSystemWatcher watcher;
			try
			{
				watcher = Start(folder, true);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
			{
				// Not scanning again here: the scan would try this folder again, and fail again.
				if (Directory.Exists(folder))
					OnWatchError(e, false);
				return;
			}

			bool added;
			lock (_lock)
			{
				added = !_disposed && !_folders.ContainsKey(folder);
				if (added)
					_folders.Add(folder, watcher);
			}
			if (!added)
			{
				watcher.Dispose();
				return;
			}

			// Files may have been written into the folder before its watcher started.
			if (reportFiles)
				foreach (var file in ProjectChanges.SourceFiles(_projectDir, folder, _ignoreCase))
					Report(file);
		}

		void RemoveFolder(string folder)
		{
			FileSystemWatcher watcher;
			lock (_lock)
				if (!_folders.Remove(folder, out watcher))
					return;
			watcher.Dispose();
		}

		void OnChanged(object sender, FileSystemEventArgs e) => Report(e.FullPath);

		// On Linux a new folder is watched only once its creation is handled, so files written
		// into it before then are never reported. Only creations and renames are scanned: on
		// Windows a folder also reports Changed whenever an entry in it changes.
		void OnCreated(object sender, FileSystemEventArgs e)
		{
			if (!Directory.Exists(e.FullPath))
			{
				Report(e.FullPath);
				return;
			}
			if (!IsExcluded(e.FullPath))
				foreach (var file in ProjectChanges.SourceFiles(_projectDir, e.FullPath, _ignoreCase))
					Report(file);
		}

		void OnRootCreated(object sender, FileSystemEventArgs e)
		{
			if (Directory.Exists(e.FullPath))
				AddFolder(e.FullPath, true);
		}

		void OnRootRenamed(object sender, RenamedEventArgs e)
		{
			RemoveFolder(e.OldFullPath);
			OnRootCreated(sender, e);
		}

		void OnRootDeleted(object sender, FileSystemEventArgs e) => RemoveFolder(e.FullPath);

		void OnError(object sender, ErrorEventArgs e)
		{
			// A folder that was deleted can make its watcher fail before the deletion is seen.
			var path = ((FileSystemWatcher)sender).Path;
			if (!Directory.Exists(path))
			{
				RemoveFolder(path);
				return;
			}
			OnWatchError(e.GetException(), true);
		}

		void OnWatchError(Exception e, bool rescan)
		{
			var hint = _isLinux ? ProjectChanges.InotifyLimitHint(e) : null;
			if (hint == null)
				PreviewLog.Debug("Watching the project for changes failed: " + e.Message);
			else if (Interlocked.Exchange(ref _reportedLimit, 1) == 0)
				PreviewLog.Error(hint);

			if (rescan)
				RequestRescan();
		}

		// Buffer overflows come in bursts during a build, so they are answered with one scan.
		void RequestRescan()
		{
			if (Interlocked.Exchange(ref _rescanRequested, 1) == 1)
				return;

			Task.Delay(500).ContinueWith(_ =>
			{
				Volatile.Write(ref _rescanRequested, 0);
				Rescan();
			});
		}

		// Reports the files written since they were last seen, and catches up on top-level
		// folders created or deleted while events were lost.
		internal void Rescan()
		{
			var files = ProjectChanges.SourceFiles(_projectDir, _projectDir, _ignoreCase).ToList();
			var folders = TopLevelFolders();

			var changed = new List<string>();
			lock (_lock)
			{
				if (_disposed)
					return;

				var seen = new HashSet<string>(files, PathComparer);
				foreach (var gone in _writeTimes.Keys.Where(file => !seen.Contains(file)).ToList())
					_writeTimes.Remove(gone);

				foreach (var file in files)
					if (!_writeTimes.TryGetValue(file, out var known) || known != WriteTime(file))
						changed.Add(file);
			}

			var existing = new HashSet<string>(folders, PathComparer);
			foreach (var folder in WatchedFolders.Where(folder => !existing.Contains(folder)))
				RemoveFolder(folder);
			foreach (var folder in folders)
				AddFolder(folder, false);

			foreach (var file in changed)
				Report(file);
		}

		void Report(string path)
		{
			if (IsExcluded(path) || Directory.Exists(path))
				return;

			lock (_lock)
			{
				if (_disposed)
					return;
				_writeTimes[path] = WriteTime(path);
				_paths.OnNext(path);
			}
		}

		bool IsExcluded(string path) => ProjectChanges.IsExcluded(_projectDir, path, _ignoreCase);

		static DateTime WriteTime(string path)
		{
			try
			{
				return File.GetLastWriteTimeUtc(path);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				return DateTime.MinValue;
			}
		}

		public void Dispose()
		{
			List<FileSystemWatcher> watchers;
			lock (_lock)
			{
				if (_disposed)
					return;
				_disposed = true;
				watchers = _folders.Values.ToList();
				_folders.Clear();
			}

			_poll?.Dispose();
			_root?.Dispose();
			foreach (var watcher in watchers)
				watcher.Dispose();
		}
	}
}
