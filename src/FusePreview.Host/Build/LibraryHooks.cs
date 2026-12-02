using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uno.Build.Libraries;
using Uno.Configuration;

namespace Fuse.Preview
{
	// The dashboard's Network tab is told about requests and WebSockets by hooks in uno's
	// Uno.Net.Http and fuselibs' Fuse.WebSockets, which older versions do not have. Fuse.Preview.Core
	// compiles its reporters only when the app's libraries have them (the defines below), so an
	// app with older ones still previews, without what they would report.
	public static class LibraryHooks
	{
		public sealed class Hook
		{
			public string Define;
			public string Library;
			public string File;
			public string Shows;
			public string Needs;
		}

		public static readonly Hook[] All =
		{
			new Hook
			{
				Define = "FUSE_PREVIEW_HTTP", Library = "Uno.Net.Http", File = "HttpObserver.uno",
				Shows = "HTTP requests", Needs = "a uno with Uno.Net.Http.HttpObserver",
			},
			new Hook
			{
				Define = "FUSE_PREVIEW_WEBSOCKETS", Library = "Fuse.WebSockets", File = "WebSocketObserver.uno",
				Shows = "WebSockets", Needs = "a fuselibs with Fuse.WebSocket.WebSocketObserver",
			},
		};

		static readonly HashSet<string> Told = new HashSet<string>();

		// The hooks the app's libraries have; those they lack are named once in the log.
		public static IReadOnlyList<Hook> Find(string projectDirectory)
		{
			var cache = OpenCache(projectDirectory);
			var found = new List<Hook>();
			foreach (var hook in All)
			{
				if (cache != null && Has(cache, hook))
					found.Add(hook);
				else
					lock (Told)
						if (Told.Add(hook.Define))
							PreviewLog.Info("The dashboard's Network tab does not show " + hook.Shows + ": that needs " + hook.Needs + ".");
			}
			return found;
		}

		// Where uno finds the project's libraries; null if that cannot be told.
		static BundleCache OpenCache(string projectDirectory)
		{
			try
			{
				return new BundleCache(null, UnoConfig.Current.GetDirectoryConfig(projectDirectory), null);
			}
			catch (Exception e)
			{
				PreviewLog.Debug("Could not look for the network hooks: " + e.Message);
				return null;
			}
		}

		// A library has the hook if its build lists the file, or its sources have it (a checkout
		// whose build is out of date, which the build brings up to date).
		static bool Has(BundleCache cache, Hook hook)
		{
			try
			{
				var bundle = cache.GetBundle(hook.Library);
				if (bundle == null || bundle.IsUnknown)
					return false;
				if (bundle.SourceFiles.Any(f => Path.GetFileName(f.UnixPath) == hook.File))
					return true;
				return cache.SearchPaths
					.Select(build => Path.Combine(Path.GetDirectoryName(build.TrimEnd('/', Path.DirectorySeparatorChar)), hook.Library, hook.File))
					.Any(File.Exists);
			}
			catch (Exception e)
			{
				PreviewLog.Debug("Could not look for " + hook.File + " in " + hook.Library + ": " + e.Message);
				return false;
			}
		}
	}
}
