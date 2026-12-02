using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uno.ProjectFormat;

namespace Fuse.Preview
{
	// The project's UX files as the host compiles them, and how the elements made from them
	// name them, so a file an editor points at can be matched to those elements.
	static class UxFiles
	{
		public static readonly bool IsWindows = OperatingSystem.IsWindows();
		public static readonly bool IgnoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

		// The paths the UX is compiled from, as the project lists them.
		public static IReadOnlyList<string> Of(string projectPath)
		{
			var project = Project.Load(projectPath);
			return project.UXFiles
				.Select(f => Path.Combine(project.RootDirectory, f.NativePath))
				.ToList();
		}

		// The UX file that path names, or null. Windows and macOS file systems ignore case
		// (by default), so a path typed or sent by an editor may differ in case from the
		// project's; Windows paths may also use either slash.
		public static string Find(string path, IEnumerable<string> uxFiles, bool isWindows, bool ignoreCase)
		{
			var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
			var wanted = Comparable(path, isWindows);
			return uxFiles.FirstOrDefault(f => string.Equals(Comparable(f, isWindows), wanted, comparison));
		}

		// Like Find, but with symbolic links resolved on both sides: an editor and the host may
		// reach the same file through different links, e.g. macOS's /tmp, which is /private/tmp.
		public static string FindThroughLinks(string path, IReadOnlyList<string> uxFiles, bool isWindows, bool ignoreCase) =>
			FindThroughLinks(path, uxFiles, ResolveLinks(uxFiles), isWindows, ignoreCase);

		// resolved is ResolveLinks(uxFiles), kept by callers that look up many paths.
		public static string FindThroughLinks(string path, IReadOnlyList<string> uxFiles, IReadOnlyList<string> resolved, bool isWindows, bool ignoreCase)
		{
			var match = Find(WithoutLinks(path), resolved, isWindows, ignoreCase);
			for (var i = 0; match != null && i < resolved.Count; ++i)
				if (ReferenceEquals(resolved[i], match))
					return uxFiles[i];
			return null;
		}

		public static IReadOnlyList<string> ResolveLinks(IEnumerable<string> paths) =>
			paths.Select(f => WithoutLinks(f)).ToList();

		// A full path with every link in it replaced by what it points at. A link's target may
		// itself go through links; depth stops a loop of them.
		static string WithoutLinks(string fullPath) => WithoutLinks(fullPath, 0);

		static string WithoutLinks(string fullPath, int depth)
		{
			var root = Path.GetPathRoot(fullPath) ?? "";
			var result = root;
			var parts = fullPath.Substring(root.Length).Split(
				new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
				StringSplitOptions.RemoveEmptyEntries);
			foreach (var part in parts)
			{
				result = Path.Combine(result, part);
				try
				{
					var target = new FileInfo(result).ResolveLinkTarget(returnFinalTarget: true);
					if (target != null && depth < 32)
						result = WithoutLinks(Path.GetFullPath(target.FullName), depth + 1);
				}
				catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
				{
				}
			}
			return result;
		}

		static string Comparable(string path, bool isWindows) => isWindows ? path.Replace('\\', '/') : path;

		// The SourceFileName the UX compiler gives the elements of a UX file (uno's
		// UXIL Compiler.AutoBindSourceFileName): its full path after the project directory's,
		// with '/' separators. Both paths must be full paths. Files outside the project directory
		// get the same cut, so the result still matches what the elements carry.
		public static string SourceFileName(string projectDirectory, string uxFile, bool isWindows)
		{
			var directory = Comparable(projectDirectory, isWindows);
			var file = Comparable(uxFile, isWindows);
			return file.Length > directory.Length + 1 ? file.Substring(directory.Length + 1) : file;
		}
	}
}
