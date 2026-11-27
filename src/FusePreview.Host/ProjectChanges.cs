using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;

namespace Fuse.Preview
{
	// The files saved in a project, leaving out build output and hidden folders. Editors write a
	// file in several steps, so each file is reported once it has settled, and files saved
	// together come together; a file that keeps changing does not hold back the others.
	static class ProjectChanges
	{
		public static IObservable<IList<string>> Watch(string projectDir)
		{
			return Observable.Using(
				() => new FileSystemWatcher(projectDir) { IncludeSubdirectories = true, EnableRaisingEvents = true },
				watcher => Observable.Merge(
						Paths<FileSystemEventHandler, FileSystemEventArgs>(h => watcher.Changed += h, h => watcher.Changed -= h),
						Paths<FileSystemEventHandler, FileSystemEventArgs>(h => watcher.Created += h, h => watcher.Created -= h),
						Paths<RenamedEventHandler, RenamedEventArgs>(h => watcher.Renamed += h, h => watcher.Renamed -= h))
					.Where(path => !IsBuildOutput(projectDir, path))
					.GroupBy(path => path)
					.SelectMany(writes => writes.Throttle(TimeSpan.FromMilliseconds(300)))
					.Buffer(TimeSpan.FromMilliseconds(100))
					.Where(paths => paths.Count > 0));
		}

		// .ux files and the .unoproj, which need the UX compiled again; other files are assets.
		public static bool IsMarkup(string path)
		{
			var ext = Path.GetExtension(path);
			return ext == ".ux" || ext == ".unoproj";
		}

		static readonly string[] CodeExtensions =
		{
			".uno", ".unoproj", ".java", ".kt", ".m", ".mm", ".h", ".hpp", ".c", ".cc", ".cpp", ".swift",
		};

		// Code built into the app, which only a rebuild brings in: Uno, the native code it
		// includes, and the .unoproj, which says what the app is built from.
		public static bool IsCode(string path)
		{
			return CodeExtensions.Contains(Path.GetExtension(path));
		}

		static IObservable<string> Paths<THandler, TArgs>(Action<THandler> add, Action<THandler> remove)
			where TArgs : FileSystemEventArgs
		{
			return Observable.FromEventPattern<THandler, TArgs>(add, remove).Select(e => e.EventArgs.FullPath);
		}

		static bool IsBuildOutput(string projectDir, string path)
		{
			var relative = Path.GetRelativePath(projectDir, path).Replace('\\', '/');
			return relative.StartsWith("build/")
				|| relative.Split('/').Any(part => part.StartsWith(".") || part == "node_modules");
		}
	}
}
