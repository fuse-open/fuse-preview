using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace Fuse.Preview
{
	// Entry point for the CLI: hosts the preview of one project and hands each successful
	// build to the caller, which installs it.
	public static class PreviewRunner
	{
		public static readonly string[] Targets = { "android", "android-emu", "ios", "ios-sim" };

		// Starts the proxy the preview app connects to, registers this project with it, builds,
		// and waits for Ctrl+C.
		public static void StartHost(int port, string projectPath, string target, Action<string> onBuilt = null)
		{
			// The build runs before anything is launched, so the toolchain paths have to be
			// in place already.
			EnsureEnvironment(target);

			using (var proxy = ProxyServer.Start(PreviewLog.Info, port))
			using (var server = new SimulatorServer(port + 1, port, projectPath, "dev", target, onBuilt))
			{
				proxy.AddProject(port + 1, "", projectPath, new string[0]);
				PreviewLog.Info("Proxy listening on port " + port + ", host on " + (port + 1) + " (Ctrl+C to stop)");

				using (var stop = new ManualResetEventSlim())
				{
					Console.CancelKeyPress += (s, e) => { e.Cancel = true; stop.Set(); };
					stop.Wait();
				}
			}
		}

		static void EnsureEnvironment(string target)
		{
			if (IsAndroid(target))
				Launch.Android.EnsureEnvironment();
			else if (IsIos(target))
				Launch.Ios.EnsureEnvironment();
		}

		public static bool IsAndroid(string target) => target == "android" || target == "android-emu";
		public static bool IsIos(string target) => target == "ios" || target == "ios-sim";

		internal static Uno.Build.BuildTarget TargetFor(string target)
		{
			switch (target)
			{
				// android-emu differs only in which device it installs to: uno's emulator
				// target pins the APK to x86_64, which is wrong on ARM hosts, and Fuse
				// does not use the ANDROID_EMU define.
				case "android-emu":
				case "android": return PreviewTarget.Android;
				case "ios": return PreviewTarget.iOS;
				case "ios-sim": return PreviewTarget.iOSSim;
				default: throw new ArgumentException("Unknown preview target '" + target + "'", nameof(target));
			}
		}

		internal static string FindArtifact(string projectPath, string target)
		{
			var root = Path.Combine(Path.GetDirectoryName(projectPath), "build", "preview", "previewhost");
			if (!Directory.Exists(root))
				return null;

			if (IsIos(target))
			{
				// xcodebuild writes build/<Configuration>-iphonesimulator/<Name>.app; the
				// device build is the fallback, since a stale simulator bundle may not exist.
				var bundles = Directory.GetDirectories(root, "*.app", SearchOption.AllDirectories)
					.Where(d => !d.Contains(".app" + Path.DirectorySeparatorChar))
					.ToArray();

				return bundles.FirstOrDefault(d => d.Contains("-iphonesimulator"))
					?? bundles.OrderBy(d => d.Length).FirstOrDefault();
			}

			var found = Directory.GetFiles(root, "*.apk", SearchOption.AllDirectories);
			return found.Length == 0
				? null
				: found.OrderByDescending(f => new FileInfo(f).Length).First();
		}
	}
}
