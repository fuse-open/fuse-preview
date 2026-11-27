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
		// The toolchain resolves these from the config first, then the environment. An
		// in-process build has no shell environment to inherit, so mirror the same order.
		public static void EnsureEnvironment()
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

			PreviewLog.Debug("android sdk=" + sdk + " jdk=" + jdk);
		}

		// Reverses the proxy port so 127.0.0.1:<port> on the device reaches this machine.
		// With hardwareOnly, emulators are left alone (android-emu has one of them).
		public static void Launch(
			string projectPath, string apk, int port, string device = null,
			bool emulator = false, string avd = null, bool hardwareOnly = false, bool tablet = false)
		{
			EnsureEnvironment();

			var adb = new Adb(AdbPath());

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
				return null;
			}
			if (devices.Length == 1)
				return devices[0];
			if (devices.Length == 0)
			{
				PreviewLog.Error("No device connected; skipping launch.");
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
			var exe = string.IsNullOrEmpty(sdk) ? "" : Path.Combine(sdk, "emulator", "emulator");
			if (!File.Exists(exe))
			{
				PreviewLog.Error("No emulator is running and the emulator binary was not found under $ANDROID_SDK.");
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

			string serial = null;
			for (var i = 0; i < 90 && serial == null; ++i)
			{
				// It quits at once when it cannot run, e.g. without enough disk space, and
				// says why in its output above.
				if (process != null && process.HasExited)
				{
					PreviewLog.Error("The emulator stopped (exit code " + process.ExitCode + "); its output above says why.");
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
			var sdk = Environment.GetEnvironmentVariable("ANDROID_SDK");
			if (!string.IsNullOrEmpty(sdk))
			{
				var adb = Path.Combine(sdk, "platform-tools", "adb");
				if (File.Exists(adb))
					return adb;
			}

			return File.Exists("/usr/bin/adb") ? "/usr/bin/adb" : "adb";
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

			public string[] AttachedDevices()
			{
				return Tool.Capture(_exe, "devices")
					.Split('\n')
					.Skip(1)
					.Select(line => line.Trim().Split('\t'))
					.Where(parts => parts.Length == 2 && parts[1] == "device")
					.Select(parts => parts[0])
					.ToArray();
			}
		}
	}
}
