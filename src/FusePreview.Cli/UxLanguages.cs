using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fuse.Preview;

namespace FusePreview.Cli
{
	// The UxLanguage of each project, kept until the project's catalog or ux:Class definitions
	// change. The definitions are read from the project's UX files, and from the editor's text
	// of the file asked about, which may not be saved.
	sealed class UxLanguages
	{
		readonly Func<string, string> _projectOf;
		readonly Func<string, UxCatalog> _loadCatalog;
		readonly Dictionary<string, (DateTime Time, List<UxClass> Classes)> _files = new Dictionary<string, (DateTime, List<UxClass>)>();
		readonly Dictionary<string, (string Key, UxLanguage Language)> _languages = new Dictionary<string, (string, UxLanguage)>();
		readonly HashSet<string> _toldNoCatalog = new HashSet<string>();
		readonly Action<string> _log;

		/// <param name="loadCatalog">The catalog at a path, or null; UxCatalog.Load by default.</param>
		public UxLanguages(Func<string, string> projectOf, Action<string> log, Func<string, UxCatalog> loadCatalog = null)
		{
			_projectOf = projectOf;
			_log = log;
			_loadCatalog = loadCatalog ?? UxCatalog.Load;
		}

		// Null when the file is in no project.
		public UxLanguage For(string file, string text)
		{
			var project = _projectOf(file);
			if (project == null)
				return null;

			var catalogPath = UxCatalog.PathFor(project);
			var catalogTime = File.Exists(catalogPath) ? File.GetLastWriteTimeUtc(catalogPath) : DateTime.MinValue;
			var classes = ClassesOf(project, file, text);
			var key = catalogTime.Ticks + "\n" + string.Join("\n", classes.Select(c =>
				c.Name + " " + c.BaseTag + " " + c.File + ":" + c.Line + " " + string.Join(",", c.Properties.Select(p => p.Name + ":" + p.Type))));

			lock (_languages)
			{
				if (_languages.TryGetValue(project, out var cached) && cached.Key == key)
					return cached.Language;

				var catalog = catalogTime == DateTime.MinValue ? null : _loadCatalog(catalogPath);
				if (catalog == null && _toldNoCatalog.Add(project))
					_log("No UX types for " + project + " yet: completion knows only its ux:Class definitions until a preview of it has built once.");
				var language = new UxLanguage(catalog, classes);
				_languages[project] = (key, language);
				return language;
			}
		}

		List<UxClass> ClassesOf(string project, string file, string text)
		{
			var classes = new List<UxClass>();
			foreach (var ux in UxFilesIn(Path.GetDirectoryName(project)))
			{
				if (string.Equals(ux, file, StringComparison.Ordinal))
				{
					classes.AddRange(UxClass.In(file, text));
					continue;
				}

				DateTime time;
				try
				{
					time = File.GetLastWriteTimeUtc(ux);
				}
				catch (IOException)
				{
					continue;
				}

				lock (_files)
				{
					if (!_files.TryGetValue(ux, out var known) || known.Time != time)
					{
						string contents;
						try
						{
							contents = File.ReadAllText(ux);
						}
						catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
						{
							continue;
						}
						known = (time, UxClass.In(ux, contents));
						_files[ux] = known;
					}
					classes.AddRange(known.Classes);
				}
			}
			return classes;
		}

		// The project's UX files, leaving out build output and installed packages.
		static IEnumerable<string> UxFilesIn(string directory)
		{
			var pending = new Stack<string>();
			pending.Push(directory);
			while (pending.Count > 0)
			{
				var dir = pending.Pop();
				string[] files, dirs;
				try
				{
					files = Directory.GetFiles(dir, "*.ux");
					dirs = Directory.GetDirectories(dir);
				}
				catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
				{
					continue;
				}
				foreach (var f in files)
					yield return f;
				foreach (var d in dirs)
				{
					var name = Path.GetFileName(d);
					if (name != "build" && name != "node_modules" && name != ".uno" && !name.StartsWith("."))
						pending.Push(d);
				}
			}
		}
	}
}
