using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Outracks.Simulator;
using Outracks.Simulator.Protocol;
using Uno.Logging;

namespace Fuse.Preview
{
	// Public entry point for the CLI: build a preview app in-process.
	public static class PreviewRunner
	{
		public static string Build(string projectPath, string unoVersion, bool verbose, string target = "dotnet")
		{
			if (target.StartsWith("android"))
				EnsureAndroidEnvironment();
			else if (target.StartsWith("ios"))
				EnsureAppleEnvironment();

			var log = new Log(Console.Out, Console.Error);
			var builder = new UnoBuild(unoVersion, TargetFor(target));

			var result = builder.TryBuild(
				new BuildProject(projectPath, ImmutableList<string>.Empty, false, verbose),
				log);

			if (!result.HasValue)
			{
				// The android backend builds the APK and then unwinds with
				// CilBackendEarlyOut, so a produced artifact still means success. The other
				// targets report failures properly and may leave an older artifact behind.
				if (target.StartsWith("android"))
				{
					var artifact = FindArtifact(projectPath, target);
					if (artifact != null)
					{
						Console.WriteLine("Preview build: " + artifact);
						return artifact;
					}
				}

				Console.Error.WriteLine("Preview build failed.");
				return null;
			}

			// The Xcode product uno reports is the device path, so look for the bundle.
			if (target.StartsWith("ios"))
			{
				var app = FindArtifact(projectPath, target);
				if (app != null)
				{
					Console.WriteLine("Preview build: " + app);
					return app;
				}
			}

			Console.WriteLine("Preview build: " + result.Value.Assembly);
			return result.Value.Assembly;
		}

		// The toolchain resolves these from the config first, then the environment.
		// An in-process build has no shell environment to inherit, so mirror the
		// same order here and log what was used.
		static void EnsureAndroidEnvironment()
		{
			var config = Uno.Configuration.UnoConfig.Current;

			var sdk = config.GetFullPathArray("android.sdk", "android.sdk.directory").FirstOrDefault();
			var jdk = config.GetFullPathArray("java.jdk", "java.jdk.directory").FirstOrDefault();

			if (string.IsNullOrEmpty(sdk))
				sdk = Environment.GetEnvironmentVariable("ANDROID_SDK")
					?? Environment.GetEnvironmentVariable("ANDROID_HOME");

			if (string.IsNullOrEmpty(sdk))
				sdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
					"Library", "Android", "sdk");

			if (string.IsNullOrEmpty(jdk))
				jdk = Environment.GetEnvironmentVariable("JAVA_HOME");

			if (string.IsNullOrEmpty(jdk))
				jdk = "/Applications/Android Studio.app/Contents/jbr/Contents/Home";

			if (Directory.Exists(sdk))
				Environment.SetEnvironmentVariable("ANDROID_SDK", sdk);
			else
				sdk = "(not found)";

			if (Directory.Exists(jdk))
				Environment.SetEnvironmentVariable("JAVA_HOME", jdk);
			else
				jdk = "(not found)";

			if (Environment.GetEnvironmentVariable("FUSE_PREVIEW_DEBUG") == "1")
				Console.Error.WriteLine("android sdk=" + sdk + " jdk=" + jdk);
		}

		// xcodebuild refuses to run when xcode-select points at the command line tools,
		// which is the default on a machine that also has Xcode installed.
		static void EnsureAppleEnvironment()
		{
			var developerDir = Environment.GetEnvironmentVariable("DEVELOPER_DIR");
			if (!Directory.Exists(developerDir))
			{
				var selected = Capture("/usr/bin/xcode-select", null, "-p").Trim();
				const string xcode = "/Applications/Xcode.app/Contents/Developer";

				developerDir = selected.EndsWith("/Contents/Developer") || !Directory.Exists(xcode)
					? selected
					: xcode;
			}

			if (Directory.Exists(developerDir))
				Environment.SetEnvironmentVariable("DEVELOPER_DIR", developerDir);
			else
				developerDir = "(not found)";

			if (Environment.GetEnvironmentVariable("FUSE_PREVIEW_DEBUG") == "1")
				Console.Error.WriteLine("developer dir=" + developerDir);
		}

		// Installs and starts the preview app on the connected device, reversing the
		// proxy port so 127.0.0.1:<port> on the device reaches this machine.
		public static void LaunchAndroid(
			string projectPath, string apk, int port, string device = null,
			bool emulator = false, string avd = null)
		{
			EnsureAndroidEnvironment();

			var adb = AdbPath();
			if (adb == null)
			{
				Console.Error.WriteLine("adb not found; skipping launch.");
				return;
			}

			device = ResolveDevice(adb, device, emulator, avd);
			if (device == null)
				return;

			// adb reports a missing ABI as a bare install failure, so say what is wrong.
			var architectures = ApkArchitectures(apk);
			var abi = Capture(adb, device, "shell getprop ro.product.cpu.abi").Trim();
			if (architectures.Count > 0 && abi != "" && !architectures.Contains(abi))
			{
				Console.Error.WriteLine("The APK only has native code for " + string.Join(", ", architectures) + ", but " + device + " runs " + abi + ".");
				Console.Error.WriteLine("Add " + abi + " to the project's Android architectures.");
				return;
			}

			var project = Uno.ProjectFormat.Project.Load(projectPath);
			var package = project.GetString("Android.PreviewPackage")
				?? project.GetString("Android.Package")
				?? ("com.apps." + project.Name.ToLowerInvariant());
			var activity = package + "/." + project.Name;

			Console.WriteLine("Reversing port " + port + " and launching " + package + " on " + device);
			Run(adb, device, "reverse tcp:" + port + " tcp:" + port, false);
			// The device reaches the host one port above the proxy; reverse that too so
			// the loopback endpoint works on USB, without the device being on Wi-Fi.
			Run(adb, device, "reverse tcp:" + (port + 1) + " tcp:" + (port + 1), false);
			Run(adb, device, "install -r \"" + apk + "\"", true);
			Run(adb, device, "shell am start -n " + activity, true);
		}

		// --device wins. Otherwise android-emu wants an emulator and starts one when
		// none is running, while android takes whatever is attached, preferring a
		// real device when both kinds are.
		static string ResolveDevice(string adb, string device, bool emulator, string avd)
		{
			if (!string.IsNullOrEmpty(device))
				return device;

			var devices = AttachedDevices(adb);
			var emulators = devices.Where(IsEmulator).ToArray();
			var hardware = devices.Where(d => !IsEmulator(d)).ToArray();

			if (emulator)
			{
				if (emulators.Length == 1)
					return emulators[0];
				if (emulators.Length > 1)
					return Ambiguous(emulators);
				return StartEmulator(adb, avd);
			}

			if (hardware.Length == 1)
				return hardware[0];
			if (hardware.Length > 1)
				return Ambiguous(hardware);
			if (devices.Length == 1)
				return devices[0];
			if (devices.Length == 0)
			{
				Console.Error.WriteLine("No device connected; skipping launch.");
				return null;
			}

			return Ambiguous(devices);
		}

		static string[] AttachedDevices(string adb)
		{
			var output = Capture(adb, null, "devices");

			return output.Split('\n')
				.Skip(1)
				.Select(line => line.Trim().Split('\t'))
				.Where(parts => parts.Length == 2 && parts[1] == "device")
				.Select(parts => parts[0])
				.ToArray();
		}

		static bool IsEmulator(string serial)
		{
			return serial.StartsWith("emulator-");
		}

		static string Ambiguous(string[] devices)
		{
			Console.Error.WriteLine("More than one device connected, pass --device <serial>:");
			foreach (var device in devices)
				Console.Error.WriteLine("  " + device);

			return null;
		}

		// Boots an AVD and waits for it, since not needing a device plugged in is the
		// point of the emulator target.
		static string StartEmulator(string adb, string avd)
		{
			var sdk = Environment.GetEnvironmentVariable("ANDROID_SDK");
			var exe = string.IsNullOrEmpty(sdk) ? "" : Path.Combine(sdk, "emulator", "emulator");
			if (!File.Exists(exe))
			{
				Console.Error.WriteLine("No emulator is running and the emulator binary was not found under $ANDROID_SDK.");
				return null;
			}

			if (string.IsNullOrEmpty(avd))
			{
				var avds = Capture(exe, null, "-list-avds")
					.Split('\n')
					.Select(line => line.Trim())
					.Where(line => line != "" && !line.StartsWith("INFO"))
					.ToArray();

				if (avds.Length == 0)
				{
					Console.Error.WriteLine("No emulator is running and no AVD exists, create one in Android Studio or pass --avd <name>.");
					return null;
				}

				avd = avds[0];
			}

			Console.WriteLine("Starting emulator " + avd + ", this takes a minute or two");
			// A normal child, so stopping the preview (Ctrl+C) stops the emulator too.
			// Start one yourself to keep it between runs.
			System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-avd " + avd)
			{
				UseShellExecute = true
			});

			string serial = null;
			for (var i = 0; i < 90 && serial == null; ++i)
			{
				serial = AttachedDevices(adb).FirstOrDefault(IsEmulator);
				if (serial == null)
					Thread.Sleep(2000);
			}

			if (serial == null)
			{
				Console.Error.WriteLine("The emulator did not start.");
				return null;
			}

			for (var i = 0; i < 90; ++i)
			{
				if (Capture(adb, serial, "shell getprop sys.boot_completed").Trim() == "1")
					return serial;
				Thread.Sleep(2000);
			}

			Console.Error.WriteLine("The emulator did not finish booting.");
			return null;
		}

		// The ABIs the APK carries native code for, read straight from the archive.
		static HashSet<string> ApkArchitectures(string apk)
		{
			var result = new HashSet<string>();

			try
			{
				using (var zip = System.IO.Compression.ZipFile.OpenRead(apk))
					foreach (var entry in zip.Entries)
					{
						var parts = entry.FullName.Split('/');
						if (parts.Length == 3 && parts[0] == "lib" && parts[2].EndsWith(".so"))
							result.Add(parts[1]);
					}
			}
			catch (Exception e)
			{
				Console.Error.WriteLine("Could not read the APK: " + e.Message);
			}

			return result;
		}

		static string AdbPath()
		{
			var sdk = Environment.GetEnvironmentVariable("ANDROID_SDK");
			if (!string.IsNullOrEmpty(sdk))
			{
				var adb = Path.Combine(sdk, "platform-tools", "adb");
				if (File.Exists(adb))
					return adb;
			}

			return File.Exists("/usr/bin/adb") ? "/usr/bin/adb" : "adb";
		}

		static string Capture(string exe, string device, string args)
		{
			var info = MakeInfo(exe, device, args);
			info.RedirectStandardOutput = true;
			info.RedirectStandardError = true;

			try
			{
				using (var p = System.Diagnostics.Process.Start(info))
				{
					var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
					p.WaitForExit();
					return output;
				}
			}
			catch (Exception e)
			{
				return e.Message;
			}
		}

		static System.Diagnostics.ProcessStartInfo MakeInfo(string exe, string device, string args)
		{
			return new System.Diagnostics.ProcessStartInfo(exe,
				(string.IsNullOrEmpty(device) ? "" : "-s " + device + " ") + args)
			{
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false
			};
		}

		static void Run(string exe, string device, string args, bool echo)
		{
			var info = MakeInfo(exe, device, args);

			try
			{
				using (var p = System.Diagnostics.Process.Start(info))
				{
					var output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
					p.WaitForExit();

					if (echo)
						Console.WriteLine(output.Trim());
				}
			}
			catch (Exception e)
			{
				Console.Error.WriteLine("Failed to run " + exe + ": " + e.Message);
			}
		}

		// Installs and starts the preview app on a simulator or a connected device. The
		// simulator shares this machine's network, so the baked loopback endpoint works.
		public static void LaunchIos(string app, string device = null, bool simulator = false)
		{
			EnsureAppleEnvironment();

			const string xcrun = "/usr/bin/xcrun";
			if (!File.Exists(xcrun))
			{
				Console.Error.WriteLine("xcrun not found; install Xcode.");
				return;
			}

			if (app == null || !Directory.Exists(app))
			{
				Console.Error.WriteLine("No .app bundle to install.");
				return;
			}

			var bundle = BundleIdentifier(app);
			if (bundle == null)
			{
				Console.Error.WriteLine("Could not read CFBundleIdentifier from " + app + ".");
				return;
			}

			if (simulator)
				LaunchSimulator(xcrun, app, bundle, device);
			else
				LaunchDevice(xcrun, app, bundle, device);
		}

		static void LaunchSimulator(string xcrun, string app, string bundle, string device)
		{
			var udid = ResolveSimulator(xcrun, device);
			if (udid == null)
				return;

			if (!HasHostArchitecture(app))
				return;

			Run(xcrun, null, "simctl terminate " + udid + " " + bundle, false);
			Run(xcrun, null, "simctl install " + udid + " \"" + app + "\"", true);
			Console.WriteLine("Launching " + bundle + " on " + udid);
			Run(xcrun, null, "simctl launch " + udid + " " + bundle, true);
		}

		// The simulator only runs its own architecture, and uno's iOS simulator libraries ship
		// without an arm64 slice, so an x86_64 bundle would fail to install with a message
		// that does not say why.
		static bool HasHostArchitecture(string app)
		{
			var executable = Path.Combine(app, Path.GetFileNameWithoutExtension(app));
			if (!File.Exists(executable))
				return true;

			var host = HostArchitecture();
			var architectures = Capture("/usr/bin/lipo", null, "-archs \"" + executable + "\"").Trim();

			if (architectures.Split(' ').Contains(host))
				return true;

			Console.Error.WriteLine(app + " has " + architectures + " code, but this Mac and its simulators run " + host + ".");
			Console.Error.WriteLine("The prebuilt iOS simulator libraries in uno/lib/UnoCore/prebuilt have no " + host + " slice;");
			Console.Error.WriteLine("they have to be rebuilt from fuse-open/uno-base before ios-sim can run here.");
			return false;
		}

		static string HostArchitecture()
		{
			switch (System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture)
			{
				case System.Runtime.InteropServices.Architecture.Arm64: return "arm64";
				case System.Runtime.InteropServices.Architecture.X64: return "x86_64";
				default: return "i386";
			}
		}

		// devicectl is how Xcode installs over USB since version 15.
		static void LaunchDevice(string xcrun, string app, string bundle, string device)
		{
			if (string.IsNullOrEmpty(device))
			{
				Console.Error.WriteLine("No device given, pass --device <udid>. Connected devices:");
				Console.Error.WriteLine(Capture(xcrun, null, "devicectl list devices").Trim());
				return;
			}

			Run(xcrun, null, "devicectl device install app --device " + device + " \"" + app + "\"", true);
			Run(xcrun, null, "devicectl device process launch --device " + device + " " + bundle, true);
		}

		// A booted simulator wins; otherwise boot the named one, or the first iPhone.
		static string ResolveSimulator(string xcrun, string device)
		{
			var simulators = ListSimulators(xcrun);
			if (simulators.Count == 0)
			{
				Console.Error.WriteLine("No simulator is available, install a runtime in Xcode.");
				return null;
			}

			Simulator picked;
			if (string.IsNullOrEmpty(device))
			{
				picked = simulators.FirstOrDefault(s => s.Booted)
					?? simulators.FirstOrDefault(s => s.Name.StartsWith("iPhone"));
			}
			else
			{
				picked = simulators.FirstOrDefault(s => s.Udid.Equals(device, StringComparison.OrdinalIgnoreCase))
					?? simulators.FirstOrDefault(s => s.Name.Equals(device, StringComparison.OrdinalIgnoreCase))
					?? simulators.FirstOrDefault(s => s.Name.IndexOf(device, StringComparison.OrdinalIgnoreCase) >= 0);
			}

			if (picked == null)
			{
				Console.Error.WriteLine("No simulator matches \"" + device + "\". Available:");
				foreach (var simulator in simulators)
					Console.Error.WriteLine("  " + simulator.Name);
				return null;
			}

			if (!picked.Booted)
			{
				Console.WriteLine("Booting " + picked.Name);
				Run(xcrun, null, "simctl boot " + picked.Udid, false);
				Run(xcrun, null, "simctl bootstatus " + picked.Udid + " -b", false);
			}

			return picked.Udid;
		}

		class Simulator
		{
			public string Name;
			public string Udid;
			public bool Booted;
		}

		static readonly System.Text.RegularExpressions.Regex SimulatorLine =
			new System.Text.RegularExpressions.Regex(@"^\s+(.+?) \(([0-9A-Fa-f-]{36})\) \((Booted|Shutdown)\)");

		static List<Simulator> ListSimulators(string xcrun)
		{
			var result = new List<Simulator>();

			foreach (var line in Capture(xcrun, null, "simctl list devices available").Split('\n'))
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
			var bundle = Capture("/usr/bin/plutil", null,
				"-extract CFBundleIdentifier raw \"" + Path.Combine(app, "Info.plist") + "\"").Trim();

			return bundle == "" || bundle.IndexOf(' ') >= 0 ? null : bundle;
		}

		internal static string FindArtifact(string projectPath, string target)
		{
			var root = Path.Combine(Path.GetDirectoryName(projectPath), "build", "preview", "previewhost");
			if (!Directory.Exists(root))
				return null;

			if (target.StartsWith("ios"))
			{
				// xcodebuild writes build/<Configuration>-iphonesimulator/<Name>.app; the
				// device build is the fallback, since a stale simulator bundle may not exist.
				var bundles = Directory.GetDirectories(root, "*.app", SearchOption.AllDirectories)
					.Where(d => !d.Contains(".app" + Path.DirectorySeparatorChar))
					.ToArray();

				return bundles.FirstOrDefault(d => d.Contains("-iphonesimulator"))
					?? bundles.OrderBy(d => d.Length).FirstOrDefault();
			}

			var pattern = target.StartsWith("android") ? "*.apk" : "*.dll";
			var found = Directory.GetFiles(root, pattern, SearchOption.AllDirectories);
			return found.Length == 0
				? null
				: found.OrderByDescending(f => new FileInfo(f).Length).First();
		}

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
				default: return PreviewTarget.DotNet;
			}
		}

		// Starts the proxy the preview app connects to, registers this project with
		// it, and waits for Ctrl+C.
		public static void StartHost(int port, string projectPath, string[] defines, string target, Action<string> onBuilt = null)
		{
			// The build runs before anything is launched, so the toolchain paths have to be
			// in place already.
			if (target.StartsWith("android"))
				EnsureAndroidEnvironment();
			else if (target.StartsWith("ios"))
				EnsureAppleEnvironment();

			using (var proxy = ProxyServer.Start(msg => Console.WriteLine(msg), port))
			using (var server = new SimulatorServer(port + 1, port, projectPath, "dev", target, onBuilt, msg => Console.WriteLine(msg)))
			{
				proxy.AddProject(port + 1, "", projectPath, defines);
				Console.WriteLine("Proxy listening on port " + port + ", host on " + (port + 1) + " (Ctrl+C to stop)");

				using (var stop = new ManualResetEventSlim())
				{
					Console.CancelKeyPress += (s, e) => { e.Cancel = true; stop.Set(); };
					stop.Wait();
				}
			}
		}
	}
}
