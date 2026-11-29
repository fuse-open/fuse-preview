using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Fuse.Preview.Launch
{
	// Installs and starts the preview app on the iOS simulator or a connected device.
	public static class Ios
	{
		const string Xcrun = "/usr/bin/xcrun";

		// xcodebuild refuses to run when xcode-select points at the command line tools, which is
		// the default on a machine that also has Xcode installed. DEVELOPER_DIR wins, then
		// xcode-select when it points at an Xcode, then Xcode in /Applications (Xcode-beta too).
		public static void EnsureEnvironment()
		{
			var developerDir = Environment.GetEnvironmentVariable("DEVELOPER_DIR");
			if (!Directory.Exists(developerDir))
			{
				var selected = Tool.Capture("/usr/bin/xcode-select", "-p").Trim();
				developerDir = selected.EndsWith("/Contents/Developer")
					? selected
					: InstalledXcode() ?? selected;
			}

			if (Directory.Exists(developerDir))
				Environment.SetEnvironmentVariable("DEVELOPER_DIR", developerDir);
			else
				developerDir = "(not found)";

			PreviewLog.Debug("developer dir=" + developerDir);
		}

		static string InstalledXcode()
		{
			if (!Directory.Exists("/Applications"))
				return null;

			return Directory.GetDirectories("/Applications", "Xcode*.app")
				.OrderBy(app => Path.GetFileName(app) == "Xcode.app" ? 0 : 1)
				.ThenBy(app => app, StringComparer.Ordinal)
				.Select(app => Path.Combine(app, "Contents", "Developer"))
				.FirstOrDefault(Directory.Exists);
		}

		// The simulator shares this machine's network, so the baked loopback endpoint works.
		public static void Launch(string app, string device = null, bool simulator = false, bool tablet = false)
		{
			EnsureEnvironment();

			if (!File.Exists(Xcrun))
			{
				PreviewLog.Error("xcrun not found; install Xcode.");
				return;
			}

			if (app == null || !Directory.Exists(app))
			{
				PreviewLog.Error("No .app bundle to install.");
				return;
			}

			var bundle = BundleIdentifier(app);
			if (bundle == null)
			{
				PreviewLog.Error("Could not read CFBundleIdentifier from " + app + ".");
				return;
			}

			if (simulator)
				LaunchSimulator(app, bundle, device, tablet);
			else
				LaunchDevice(app, bundle, device);
		}

		static void LaunchSimulator(string app, string bundle, string device, bool tablet)
		{
			var udid = ResolveSimulator(device, tablet);
			if (udid == null)
				return;

			if (!HasHostArchitecture(app))
				return;

			ShowSimulator(udid);

			Tool.Run(Xcrun, "simctl terminate " + udid + " " + bundle);
			Tool.Run(Xcrun, "simctl install " + udid + " \"" + app + "\"", echo: true);
			PreviewLog.Info("Launching " + bundle + " on " + udid);
			Tool.Run(Xcrun, "simctl launch " + udid + " " + bundle, echo: true);
		}

		// simctl boots a simulator without a window, and one booted earlier may have had its
		// window closed, so open the Simulator app on it; this also brings it to the front.
		static void ShowSimulator(string udid)
		{
			var developerDir = Environment.GetEnvironmentVariable("DEVELOPER_DIR");
			var simulatorApp = string.IsNullOrEmpty(developerDir)
				? null
				: Path.Combine(developerDir, "Applications", "Simulator.app");

			Tool.Run("/usr/bin/open",
				"-a \"" + (Directory.Exists(simulatorApp) ? simulatorApp : "Simulator") + "\""
				+ " --args -CurrentDeviceUDID " + udid);
		}

		// The simulator only runs its own architecture, and an x86_64-only bundle would fail
		// to install on Apple Silicon with a message that does not say why.
		static bool HasHostArchitecture(string app)
		{
			var executable = Path.Combine(app, Path.GetFileNameWithoutExtension(app));
			if (!File.Exists(executable))
				return true;

			var host = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
			var architectures = Tool.Capture("/usr/bin/lipo", "-archs \"" + executable + "\"").Trim();

			if (architectures.Split(' ').Contains(host))
				return true;

			PreviewLog.Error(app + " has " + architectures + " code, but this Mac's simulators run " + host + ".");
			PreviewLog.Error("Every prebuilt library the app links needs an " + host + " simulator slice;");
			PreviewLog.Error("use uno 3.0.0-beta.13 and fuselibs 3.0.0-beta.12 or later, which build for the arm64 simulator.");
			return false;
		}

		// devicectl is how Xcode installs over USB since version 15.
		static void LaunchDevice(string app, string bundle, string device)
		{
			if (string.IsNullOrEmpty(device))
			{
				PreviewLog.Error("No device given, pass --device <udid>. Connected devices:");
				PreviewLog.Error(Tool.Capture(Xcrun, "devicectl list devices").Trim());
				return;
			}

			Tool.Run(Xcrun, "devicectl device install app --device " + device + " \"" + app + "\"", echo: true);
			Tool.Run(Xcrun, "devicectl device process launch --terminate-existing --device " + device + " " + bundle, echo: true);
		}

		// A booted simulator wins; otherwise boot the named one, or the first iPhone. With
		// tablet, the same for iPads: a booted iPad, or else the first one.
		static string ResolveSimulator(string device, bool tablet)
		{
			var simulators = ListSimulators();
			if (simulators.Count == 0)
			{
				PreviewLog.Error("No simulator is available, install a runtime in Xcode.");
				return null;
			}

			Simulator picked;
			if (string.IsNullOrEmpty(device))
			{
				var kind = tablet ? "iPad" : "iPhone";
				picked = simulators.FirstOrDefault(s => s.Booted && (!tablet || s.Name.StartsWith(kind)))
					?? simulators.FirstOrDefault(s => s.Name.StartsWith(kind));
				if (picked == null && tablet)
				{
					PreviewLog.Error("No iPad simulator is available; add one in Xcode (Window > Devices and Simulators).");
					return null;
				}
			}
			else
			{
				picked = simulators.FirstOrDefault(s => s.Udid.Equals(device, StringComparison.OrdinalIgnoreCase))
					?? simulators.FirstOrDefault(s => s.Name.Equals(device, StringComparison.OrdinalIgnoreCase))
					?? simulators.FirstOrDefault(s => s.Name.IndexOf(device, StringComparison.OrdinalIgnoreCase) >= 0);
			}

			if (picked == null)
			{
				PreviewLog.Error("No simulator matches \"" + device + "\". Available:");
				foreach (var simulator in simulators)
					PreviewLog.Error("  " + simulator.Name);
				return null;
			}

			if (!picked.Booted)
			{
				PreviewLog.Info("Booting " + picked.Name);
				Tool.Run(Xcrun, "simctl boot " + picked.Udid);
				Tool.Run(Xcrun, "simctl bootstatus " + picked.Udid + " -b");
			}

			return picked.Udid;
		}

		class Simulator
		{
			public string Name;
			public string Udid;
			public bool Booted;
		}

		static readonly Regex SimulatorLine =
			new Regex(@"^\s+(.+?) \(([0-9A-Fa-f-]{36})\) \((Booted|Shutdown)\)");

		static List<Simulator> ListSimulators()
		{
			var result = new List<Simulator>();

			foreach (var line in Tool.Capture(Xcrun, "simctl list devices available").Split('\n'))
			{
				var match = SimulatorLine.Match(line.TrimEnd());
				if (match.Success)
					result.Add(new Simulator
					{
						Name = match.Groups[1].Value,
						Udid = match.Groups[2].Value,
						Booted = match.Groups[3].Value == "Booted"
					});
			}

			return result;
		}

		static string BundleIdentifier(string app)
		{
			var bundle = Tool.Capture("/usr/bin/plutil",
				"-extract CFBundleIdentifier raw \"" + Path.Combine(app, "Info.plist") + "\"").Trim();

			return bundle == "" || bundle.IndexOf(' ') >= 0 ? null : bundle;
		}
	}
}
