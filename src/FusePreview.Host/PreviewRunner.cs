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

			var log = new Log(Console.Out, Console.Error);
			var builder = new UnoBuild(unoVersion, TargetFor(target));

			var result = builder.TryBuild(
				new BuildProject(projectPath, ImmutableList<string>.Empty, false, verbose),
				log);

			if (!result.HasValue)
			{
				// The android backend builds the APK and then unwinds with
				// CilBackendEarlyOut, so a produced artifact still means success.
				var artifact = FindArtifact(projectPath, target);
				if (artifact != null)
				{
					Console.WriteLine("Preview build: " + artifact);
					return artifact;
				}

				Console.Error.WriteLine("Preview build failed.");
				return null;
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

		internal static string FindArtifact(string projectPath, string target)
		{
			var root = Path.Combine(Path.GetDirectoryName(projectPath), "build", "preview", "previewhost");
			if (!Directory.Exists(root))
				return null;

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
				default: return PreviewTarget.DotNet;
			}
		}

		// Starts the proxy the preview app connects to, registers this project with
		// it, and waits for Ctrl+C.
		public static void StartHost(int port, string projectPath, string[] defines, string target, Action<string> onBuilt = null)
		{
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
