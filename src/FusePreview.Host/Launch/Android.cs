using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;

namespace Fuse.Preview.Launch
{
	// Installs and starts the preview app on an Android device or emulator.
	public static class Android
	{
		// The hosts fuse-preview runs on; the Android tools differ in file names and in what
		// goes wrong with them.
		internal enum HostOs { MacOS, Windows, Linux }

		static HostOs CurrentOs =>
			OperatingSystem.IsWindows() ? HostOs.Windows
			: OperatingSystem.IsMacOS() ? HostOs.MacOS
			: HostOs.Linux;

		// The toolchain resolves these from the config first, then the environment. An
		// in-process build has no shell environment to inherit, so mirror the same order.
		public static void EnsureEnvironment()
		{
			var config = Uno.Configuration.UnoConfig.Current;

			var variables = ToolchainVariables(
				config.GetFullPathArray("android.sdk", "android.sdk.directory").FirstOrDefault(),
				config.GetFullPathArray("java.jdk", "java.jdk.directory").FirstOrDefault(),
				Environment.GetEnvironmentVariable,
				Uno.Build.Targets.Utilities.AndroidToolchain.FindSdk,
				Uno.Build.Targets.Utilities.AndroidToolchain.FindJdk,
				Uno.Build.Targets.Utilities.AndroidToolchain.JavaVersion,
				PreviewLog.Info);

			foreach (var variable in variables)
				Environment.SetEnvironmentVariable(variable.Key, variable.Value);

			// Without a JDK, gradle still finds java on PATH.
			PreviewLog.Debug("android sdk=" + (variables.TryGetValue("ANDROID_SDK", out var sdk) ? sdk : "(not found)")
				+ " jdk=" + (variables.TryGetValue("JAVA_HOME", out var jdk) ? jdk : "(none, java on PATH)"));
		}

		// The variables to set: the SDK from the config, else uno's search (ANDROID_SDK,
		// ANDROID_HOME, ANDROID_SDK_ROOT, then where Android Studio puts it on this OS); the
		// JDK from the config, else JAVA_HOME, else uno's search for a JDK recent enough.
		// JAVA_HOME is left alone without a JDK, since an old one would stop uno looking.
		// adb and the emulator read ANDROID_HOME, which is set unless the user already has.
		// javaVersion gives a JDK's major version (0 when unknown); report is told when an
		// old JAVA_HOME is passed over.
		internal static Dictionary<string, string> ToolchainVariables(
			string configSdk, string configJdk, Func<string, string> env, Func<string> findSdk, Func<string> findJdk,
			Func<string, int> javaVersion = null, Action<string> report = null)
		{
			var variables = new Dictionary<string, string>();

			var sdk = NonEmpty(configSdk) ?? findSdk();
			if (Directory.Exists(sdk))
			{
				variables["ANDROID_SDK"] = sdk;
				if (string.IsNullOrEmpty(env("ANDROID_HOME")))
					variables["ANDROID_HOME"] = sdk;
			}

			var jdk = NonEmpty(configJdk) ?? ChooseJdk(NonEmpty(env("JAVA_HOME")), findJdk, javaVersion ?? (_ => 0), report);
			if (Directory.Exists(jdk))
				variables["JAVA_HOME"] = jdk;

			return variables;
		}

		// The Android Gradle Plugin needs Java 17, and a leftover JAVA_HOME for an older one is
		// common, so a JDK uno finds is used instead. A JAVA_HOME of unknown version is trusted.
		static string ChooseJdk(string javaHome, Func<string> findJdk, Func<string, int> javaVersion, Action<string> report)
		{
			if (javaHome == null)
				return findJdk();

			var version = javaVersion(javaHome);
			if (version == 0 || version >= MinJavaVersion)
				return javaHome;

			var found = findJdk();
			if (found == null)
				return javaHome;

			report?.Invoke("JAVA_HOME (" + javaHome + ") is Java " + version + "; using " + found + " instead.");
			return found;
		}

		// The oldest JDK the Android Gradle Plugin in uno's app template runs on.
		const int MinJavaVersion = 17;

		static string NonEmpty(string value)
		{
			return string.IsNullOrEmpty(value) ? null : value;
		}

		// Reverses the proxy port so 127.0.0.1:<port> on the device reaches this machine.
		// With hardwareOnly, emulators are left alone (android-emu has one of them).
		public static void Launch(
			string projectPath, string apk, int port, string device = null,
			bool emulator = false, string avd = null, bool hardwareOnly = false, bool tablet = false)
		{
			EnsureEnvironment();

			var adbPath = AdbPath();
			if (adbPath == null)
			{
				PreviewLog.Error("adb not found; install the Android SDK platform-tools, or set ANDROID_HOME to the Android SDK.");
				return;
			}

			var adb = new Adb(adbPath);

			device = ResolveDevice(adb, device, emulator, avd, hardwareOnly, tablet);
			if (device == null)
				return;

			// adb reports a missing ABI as a bare install failure, so say what is wrong.
			var architectures = ApkArchitectures(apk);
			var abi = adb.Capture(device, "shell getprop ro.product.cpu.abi").Trim();
			if (IsAbiName(abi) && architectures.Count > 0 && !architectures.Contains(abi))
			{
				PreviewLog.Error("The APK only has native code for " + string.Join(", ", architectures) + ", but " + device + " runs " + abi + ".");
				PreviewLog.Error("Add " + abi + " to the project's Android architectures.");
				return;
			}

			var project = Uno.ProjectFormat.Project.Load(projectPath);
			var package = project.GetString("Android.PreviewPackage")
				?? project.GetString("Android.Package")
				?? ("com.apps." + project.Name.ToLowerInvariant());
			var activity = package + "/." + project.Name;

			PreviewLog.Info("Reversing port " + port + " and launching " + package + " on " + device);
			adb.Run(device, "reverse tcp:" + port + " tcp:" + port);
			// The device reaches the host one port above the proxy; reverse that too so
			// the loopback endpoint works on USB, without the device being on Wi-Fi.
			adb.Run(device, "reverse tcp:" + (port + 1) + " tcp:" + (port + 1));
			adb.Run(device, "install -r \"" + apk + "\"", echo: true);
			adb.Run(device, "shell am start -n " + activity, echo: true);
		}

		// --device wins. Otherwise android-emu wants an emulator and starts one when
		// none is running, while android takes whatever is attached, preferring a
		// real device when both kinds are. With tablet, android-emu wants a tablet
		// emulator, and makes one when there is none.
		static string ResolveDevice(Adb adb, string device, bool emulator, string avd, bool hardwareOnly, bool tablet)
		{
			if (!string.IsNullOrEmpty(device))
				return device;

			var devices = adb.AttachedDevices();
			var emulators = devices.Where(IsEmulator).ToArray();
			var hardware = devices.Where(d => !IsEmulator(d)).ToArray();

			if (emulator && tablet && string.IsNullOrEmpty(avd))
			{
				var home = AndroidAvds.Home();
				var tablets = AndroidAvds.List(home).Where(a => a.IsTablet).Select(a => a.Name).ToList();
				var running = emulators.Where(e => tablets.Contains(RunningAvd(adb, e))).ToArray();
				if (running.Length == 1)
					return running[0];
				if (running.Length > 1)
					return Ambiguous(running);

				var name = tablets.FirstOrDefault()
					?? AndroidAvds.CreateTablet(home, Environment.GetEnvironmentVariable("ANDROID_SDK"));
				return name == null ? null : StartEmulator(adb, name);
			}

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
			if (hardwareOnly)
			{
				PreviewLog.Error("No Android device connected for 'android' (the emulator is for 'android-emu'); skipping it.");
				ExplainUnusable(adb);
				return null;
			}
			if (devices.Length == 1)
				return devices[0];
			if (devices.Length == 0)
			{
				PreviewLog.Error("No device connected; skipping launch.");
				ExplainUnusable(adb);
				return null;
			}

			return Ambiguous(devices);
		}

		// "emu avd name" answers with the name, then OK.
		static string RunningAvd(Adb adb, string serial)
		{
			return adb.Capture(serial, "emu avd name").Split('\n').Select(l => l.Trim()).FirstOrDefault() ?? "";
		}

		static bool IsEmulator(string serial)
		{
			return serial.StartsWith("emulator-");
		}

		// adb lists a device it cannot use with the reason instead of "device", so say what
		// to do about it rather than claim there is none.
		static void ExplainUnusable(Adb adb)
		{
			foreach (var line in UnusableDeviceHints(adb.AllDevices(), CurrentOs))
				PreviewLog.Error(line);
		}

		internal static List<string> UnusableDeviceHints((string Serial, string State)[] devices, HostOs os)
		{
			var hints = devices
				.Where(d => d.State != "device")
				.Select(d => ExplainState(d.Serial, d.State))
				.ToList();

			if (hints.Count > 0 || devices.Length > 0)
				return hints;

			if (os == HostOs.Windows)
				hints.Add("If a phone is plugged in, install its OEM USB driver (or the Google USB Driver from the SDK Manager) and enable USB debugging.");
			else if (os == HostOs.Linux)
				hints.Add("If a phone is plugged in, check that USB debugging is on and its USB mode is not charge-only.");

			return hints;
		}

		internal static string ExplainState(string serial, string state)
		{
			if (state == "unauthorized")
				return serial + ": unauthorized - unlock the phone and accept the 'Allow USB debugging' prompt (revoke USB debugging authorizations and replug if it does not appear).";

			if (state.StartsWith("no permissions") || (serial.Length > 0 && serial.All(c => c == '?')))
				return serial + ": no permissions - add a udev rule for the device's USB vendor ID (https://developer.android.com/studio/run/device#setting-up), make sure your user is in the plugdev group, then replug it and run 'adb kill-server'.";

			if (state == "offline")
				return serial + ": offline - reconnect the device, or run 'adb reconnect'.";

			return serial + ": " + state;
		}

		static string Ambiguous(string[] devices)
		{
			PreviewLog.Error("More than one device connected, pass --device <serial>:");
			foreach (var device in devices)
				PreviewLog.Error("  " + device);

			return null;
		}

		// Boots an AVD and waits for it, since not needing a device plugged in is the
		// point of the emulator target.
		static string StartEmulator(Adb adb, string avd)
		{
			var sdk = Environment.GetEnvironmentVariable("ANDROID_SDK");
			if (string.IsNullOrEmpty(sdk))
			{
				PreviewLog.Error("No emulator is running and the Android SDK was not found; set ANDROID_HOME to it.");
				return null;
			}

			var exe = Path.Combine(sdk, "emulator", Exe("emulator"));
			if (!File.Exists(exe))
			{
				PreviewLog.Error("No emulator is running and the emulator binary was not found at " + exe + ".");
				return null;
			}

			if (string.IsNullOrEmpty(avd))
			{
				var avds = Tool.Capture(exe, "-list-avds")
					.Split('\n')
					.Select(line => line.Trim())
					.Where(line => line != "" && !line.StartsWith("INFO"))
					.ToArray();

				if (avds.Length == 0)
				{
					PreviewLog.Error("No emulator is running and no AVD exists, create one in Android Studio or pass --avd <name>.");
					return null;
				}

				// A phone, unless there is none: --tablet asks for a tablet.
				var tablets = AndroidAvds.List(AndroidAvds.Home()).Where(a => a.IsTablet).Select(a => a.Name).ToList();
				avd = avds.FirstOrDefault(a => !tablets.Contains(a)) ?? avds[0];
			}

			// Another emulator may be running already (a phone, when a tablet was asked for).
			var running = adb.AttachedDevices().Where(IsEmulator).ToList();

			PreviewLog.Info("Starting emulator " + avd + ", this takes a minute or two");
			// A normal child, so stopping the preview (Ctrl+C) stops the emulator too.
			// Start one yourself to keep it between runs.
			var process = Tool.Start(exe, "-avd " + avd);
			if (process == null)
				return null;

			string serial = null;
			for (var i = 0; i < 90 && serial == null; ++i)
			{
				// It quits at once when it cannot run, e.g. without enough disk space, and
				// says why in its output above.
				if (process.HasExited)
				{
					// Lets the last of its forwarded output be printed first; bounded, since a
					// child it left behind could hold its output open.
					process.WaitForExit(2000);
					PreviewLog.Error("The emulator stopped (exit code " + process.ExitCode + "); its output above says why.");
					foreach (var line in AccelerationHints(CurrentOs, Environment.GetEnvironmentVariable))
						PreviewLog.Error(line);
					return null;
				}

				serial = adb.AttachedDevices().FirstOrDefault(d => IsEmulator(d) && !running.Contains(d));
				if (serial == null)
					Thread.Sleep(2000);
			}

			if (serial == null)
			{
				PreviewLog.Error("The emulator did not start.");
				return null;
			}

			for (var i = 0; i < 90; ++i)
			{
				if (adb.Capture(serial, "shell getprop sys.boot_completed").Trim() == "1")
					return serial;
				Thread.Sleep(2000);
			}

			PreviewLog.Error("The emulator did not finish booting.");
			return null;
		}

		// x86_64 and arm64 images need hardware acceleration, and the emulator quits at once
		// without it. Its own message names the problem but not the fix, which is the part
		// that differs per OS. Checking up front would slow down every start.
		internal static List<string> AccelerationHints(HostOs os, Func<string, string> env)
		{
			var hints = new List<string>();

			if (os == HostOs.Linux)
			{
				hints.Add("If it says acceleration or /dev/kvm: enable virtualization in the BIOS, check that /dev/kvm exists,");
				hints.Add("and give your user access to it with 'sudo usermod -aG kvm $USER', then log in again.");
				if (string.IsNullOrEmpty(env("DISPLAY")) && string.IsNullOrEmpty(env("WAYLAND_DISPLAY")))
					hints.Add("There is no display (DISPLAY and WAYLAND_DISPLAY are unset); start the emulator yourself with -no-window.");
			}
			else if (os == HostOs.Windows)
			{
				hints.Add("If it says acceleration or hypervisor: enable virtualization in the BIOS, then turn on Windows Hypervisor Platform");
				hints.Add("in Windows Features, or install the Android Emulator hypervisor driver from the SDK Manager.");
			}

			return hints;
		}

		// A failed adb call answers with its error text, which is not an ABI.
		static bool IsAbiName(string value)
		{
			return value != "" && value.Length < 24 && value.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_');
		}

		// The ABIs the APK carries native code for, read straight from the archive.
		static HashSet<string> ApkArchitectures(string apk)
		{
			var result = new HashSet<string>();

			try
			{
				using (var zip = ZipFile.OpenRead(apk))
					foreach (var entry in zip.Entries)
					{
						var parts = entry.FullName.Split('/');
						if (parts.Length == 3 && parts[0] == "lib" && parts[2].EndsWith(".so"))
							result.Add(parts[1]);
					}
			}
			catch (Exception e)
			{
				PreviewLog.Error("Could not read the APK: " + e.Message);
			}

			return result;
		}

		static string AdbPath()
		{
			return FindAdb(Environment.GetEnvironmentVariable("ANDROID_SDK"), Environment.GetEnvironmentVariable("PATH"), CurrentOs, File.Exists);
		}

		// The SDK's own adb, so it matches the adb server the SDK's tools start; then the
		// system's, then any on PATH. Null when there is none.
		internal static string FindAdb(string sdk, string path, HostOs os, Func<string, bool> fileExists)
		{
			var name = Exe("adb", os);

			if (!string.IsNullOrEmpty(sdk))
			{
				var adb = Path.Combine(sdk, "platform-tools", name);
				if (fileExists(adb))
					return adb;
			}

			if (os != HostOs.Windows && fileExists("/usr/bin/adb"))
				return "/usr/bin/adb";

			foreach (var dir in (path ?? "").Split(Path.PathSeparator))
			{
				var trimmed = dir.Trim().Trim('"');
				if (trimmed.Length == 0)
					continue;

				var adb = Path.Combine(trimmed, name);
				if (fileExists(adb))
					return adb;
			}

			return null;
		}

		static string Exe(string name)
		{
			return Exe(name, CurrentOs);
		}

		internal static string Exe(string name, HostOs os)
		{
			return os == HostOs.Windows ? name + ".exe" : name;
		}

		class Adb
		{
			readonly string _exe;

			public Adb(string exe)
			{
				_exe = exe;
			}

			public string Capture(string device, string args)
			{
				return Tool.Capture(_exe, "-s " + device + " " + args);
			}

			public void Run(string device, string args, bool echo = false)
			{
				Tool.Run(_exe, "-s " + device + " " + args, echo);
			}

			// Only devices ready to use: a booting emulator is "offline" until it is not.
			public string[] AttachedDevices()
			{
				return AllDevices()
					.Where(d => d.State == "device")
					.Select(d => d.Serial)
					.ToArray();
			}

			public (string Serial, string State)[] AllDevices()
			{
				return ParseDevices(Tool.Capture(_exe, "devices"));
			}
		}

		// "adb devices" prints a header, then <serial><TAB><state> per device. The state may
		// have spaces in it, e.g. "no permissions (missing udev rules? ...)".
		internal static (string Serial, string State)[] ParseDevices(string output)
		{
			return output
				.Split('\n')
				.Skip(1)
				.Select(line => line.Trim().Split('\t'))
				.Where(parts => parts.Length == 2)
				.Select(parts => (parts[0], parts[1]))
				.ToArray();
		}
	}
}
