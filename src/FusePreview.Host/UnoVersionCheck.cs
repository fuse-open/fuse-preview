using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Uno.Configuration;
using Uno.Diagnostics;

namespace Fuse.Preview
{
	// fuse-preview carries its own build of the uno compiler, while the uno standard library
	// comes from the app's uno: @fuse-open/uno in node_modules, or a checkout named in
	// .unoconfig. The two should be the same uno version.
	public static class UnoVersionCheck
	{
		public static string CompilerVersion => UnoVersion.InformationalVersion;

		public static void WarnIfDifferent(string projectDirectory)
		{
			try
			{
				var appVersion = AppUnoVersion(projectDirectory);
				if (appVersion == null || appVersion == CompilerVersion)
					return;

				PreviewLog.Error("Warning: fuse-preview was built with uno " + CompilerVersion
					+ ", but this app uses uno " + appVersion + ".");
				PreviewLog.Error("If the preview fails to build, use the same uno version, e.g. npm install --save-dev @fuse-open/uno@" + CompilerVersion);
			}
			catch (Exception e)
			{
				PreviewLog.Debug("Could not check the app's uno version: " + e.Message);
			}
		}

		// The version in the package.json of the uno the app builds with, or null if unknown.
		public static string AppUnoVersion(string projectDirectory)
		{
			var config = UnoConfig.Current.GetDirectoryConfig(projectDirectory);

			if (config.NodeModules.TryGetValue("@fuse-open/uno", out var module))
				return PackageVersion(module);

			// A checkout lists its lib directory as a source path.
			foreach (var source in config.GetFullPathArray("SearchPaths.Sources", "Packages.SourcePaths"))
			{
				var root = Path.GetDirectoryName(source.TrimEnd(Path.DirectorySeparatorChar, '/'));
				var version = PackageVersion(root, "@fuse-open/uno");
				if (version != null)
					return version;
			}

			return null;
		}

		static string PackageVersion(string directory, string expectedName = null)
		{
			var file = Path.Combine(directory ?? "", "package.json");
			if (!File.Exists(file))
				return null;

			var json = File.ReadAllText(file);
			if (expectedName != null && !Regex.IsMatch(json, "\"name\"\\s*:\\s*\"" + Regex.Escape(expectedName) + "\""))
				return null;

			var match = Regex.Match(json, "\"version\"\\s*:\\s*\"([^\"]+)\"");
			return match.Success ? match.Groups[1].Value : null;
		}
	}
}
