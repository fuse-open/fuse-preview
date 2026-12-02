using System.Collections.Generic;
using System.IO;
using System.Linq;
using Outracks.Simulator.Bytecode;
using Uno;
using Uno.Build;
using Uno.ProjectFormat;

namespace Fuse.Preview
{
	// The app's project as the preview builds it: with an application class that connects to
	// this preview instead of the app's own, named and badged as a preview, and under the
	// preview package name the project may give.
	static class PreviewProject
	{
		static readonly TypeName ApplicationClass = TypeName.Parse("Outracks.Simulator.GeneratedApplication");

		public static Project Load(string projectPath, IReadOnlyList<string> defines, string outputDir,
			PreviewConnection connection, out BuildOptions options)
		{
			var project = Project.Load(projectPath);
			var projectDir = Path.GetDirectoryName(projectPath);
			var preambleDir = Path.Combine(outputDir, "preamble");

			Set(project, "CacheDirectory", UnixPath(Path.GetRelativePath(projectDir, Path.Combine(outputDir, "cache"))));
			AddApplicationClass(project, projectDir, preambleDir,
				ApplicationClassGenerator.CreateApplicationClass(projectPath, defines, project.Name, ApplicationClass, connection));

			var icon = PreviewIcon.Apply(project, projectDir, preambleDir, FallbackIcon());
			PreviewLog.Debug("preview icon: " + (icon ?? "uno's default"));

			UsePreviewPackageName(project);
			NamePreviewApp(project);

			options = new BuildOptions
			{
				OutputDirectory = outputDir,
				Configuration = BuildConfiguration.Preview,
				MainClass = ApplicationClass.FullName,
				Strip = true,
				// Packages are consumed from <sourcePath>/build, so edits to the preview packages
				// would otherwise be ignored by the cached copy.
				UpdateLibrary = true,
			};

			foreach (var define in defines.Append("Designer").Distinct())
			{
				// Adaptive icons come from the app's own XML, which has no preview badge.
				if (PreviewIcon.ReplacesBadge(define))
				{
					PreviewLog.Debug("preview build: leaving out " + define + " so the preview icon shows");
					continue;
				}
				options.Defines.Add(define);
			}
			foreach (var hook in LibraryHooks.Find(projectDir))
				options.Defines.Add(hook.Define);

			return project;
		}

		// The preview app's name is the app's name with " (preview)", so previews of different
		// projects can be told apart on a device. GetString only sees properties the .unoproj
		// sets, while uno defaults Title to the project name, and the app labels to Title.
		public static void NamePreviewApp(Project project)
		{
			// Read everything first: a label such as "$(Title)" expands to the Title already set.
			var title = project.GetString("Title");
			var labels = new[] { "Android.ApplicationLabel", "iOS.BundleName" }
				.Select(label => new { label, value = project.GetString(label) })
				.ToArray();

			Set(project, "Title", PreviewName(string.IsNullOrWhiteSpace(title) ? project.Name : title));
			foreach (var l in labels)
				if (!string.IsNullOrWhiteSpace(l.value))
					Set(project, l.label, PreviewName(l.value));
		}

		// The app's name as uno has it: Title, or the project's name; the file's name if it does
		// not load.
		public static string Title(string projectPath)
		{
			try
			{
				var project = Project.Load(projectPath);
				var title = project.GetString("Title");
				return string.IsNullOrWhiteSpace(title) ? project.Name : title.Trim();
			}
			catch (System.Exception)
			{
				return Path.GetFileNameWithoutExtension(projectPath);
			}
		}

		// The name comes first, as home screens cut long names short.
		public static string PreviewName(string name) => name.Trim() + " (preview)";

		// Android.PreviewPackage and iOS.PreviewBundleIdentifier let the preview app be installed
		// next to the app itself.
		static void UsePreviewPackageName(Project project)
		{
			var package = project.GetString("Android.PreviewPackage");
			if (!string.IsNullOrEmpty(package))
				Set(project, "Android.Package", package);

			var bundleId = project.GetString("iOS.PreviewBundleIdentifier");
			if (!string.IsNullOrEmpty(bundleId))
				Set(project, "iOS.BundleIdentifier", bundleId);
		}

		// The package the preview app is installed as: Android.PreviewPackage, then
		// Android.Package, then uno's default. An empty value counts as unset, as above.
		public static string AndroidPackage(Project project)
		{
			var preview = project.GetString("Android.PreviewPackage");
			if (!string.IsNullOrEmpty(preview))
				return preview;
			var package = project.GetString("Android.Package");
			return !string.IsNullOrEmpty(package) ? package : "com.apps." + project.Name.ToLowerInvariant();
		}

		static void AddApplicationClass(Project project, string projectDir, string preambleDir, string code)
		{
			foreach (var dependency in ApplicationClassGenerator.Dependencies)
				project.MutableLibraryReferences.Add(new LibraryReference(project.Source, dependency));

			var file = Path.Combine(preambleDir, "$.uno");
			Directory.CreateDirectory(preambleDir);
			File.WriteAllText(file, code);

			project.MutableIncludeItems.Add(new IncludeItem(project.Source, IncludeItemType.SourceFile,
				UnixPath(Path.GetRelativePath(projectDir, file))));
		}

		// Fuse's preview icon, for apps without an icon of their own.
		static byte[] FallbackIcon()
		{
			using (var src = typeof(PreviewProject).Assembly.GetManifestResourceStream("Fuse.Preview.Icons.PreviewIcon.png"))
			using (var bytes = new MemoryStream())
			{
				if (src == null)
					return null;
				src.CopyTo(bytes);
				return bytes.ToArray();
			}
		}

		static void Set(Project project, string property, string value)
		{
			project.MutableProperties[property] = new SourceValue(project.Source, value);
		}

		static string UnixPath(string path) => path.Replace('\\', '/');
	}
}
