using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// Entry point for the CLI: hosts the preview of one project on one or more targets, and
	// hands each successful build to the caller, which installs it.
	public static class PreviewRunner
	{
		public static readonly string[] Targets = { "desktop", "android", "android-emu", "ios", "ios-sim" };

		// Starts the proxy the preview apps connect to and the host, builds for each target
		// (which the caller has checked this machine supports), and waits for Ctrl+C. onBuilt gets each target and its app. With
		// buildOnly it returns once every target is built instead. With lan, apps on other
		// machines can connect too. With rebuild, the app is built and installed again when its
		// code changes. Returns the exit code.
		public static int StartHost(int port, string projectPath, IReadOnlyList<string> targets,
			Action<string, string> onBuilt = null, bool buildOnly = false, IReadOnlyList<string> defines = null,
			bool lan = false, bool rebuild = true, bool qr = false, bool qrInvert = false)
		{
			defines = defines ?? new string[0];
			var connection = new PreviewConnection(port, lan || NeedsLan(targets), PreviewConnection.TokenFor(projectPath));

			// The builds run before anything is launched, so the toolchain paths have to be
			// in place already.
			foreach (var target in targets)
				EnsureEnvironment(target);

			if (targets.Any(IsAndroid))
				foreach (var path in NonAsciiBuildPaths(OperatingSystem.IsWindows(),
					Path.GetDirectoryName(Path.GetFullPath(projectPath)),
					Environment.GetEnvironmentVariable("ANDROID_SDK"),
					Environment.GetEnvironmentVariable("JAVA_HOME")))
					PreviewLog.Error("Warning: " + path + " has non-ASCII characters, which Android builds on Windows cannot handle;"
						+ " move it to a path with only ASCII characters, such as C:\\dev.");

			ProxyServer proxy = null;
			SimulatorServer server = null;
			try
			{
				EnsureLoopbackFree(connection.ProxyPort);
				EnsureLoopbackFree(connection.HostPort);
				proxy = new ProxyServer(connection, projectPath, defines.ToArray());
				server = new SimulatorServer(connection, projectPath, targets, onBuilt, defines, rebuild && !buildOnly && !qr,
					nativeBuild: !qr);
			}
			catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse
				|| e.SocketErrorCode == SocketError.AccessDenied)
			{
				server?.Dispose();
				proxy?.Dispose();
				// Windows refuses ports in the ranges Hyper-V, WSL and Docker reserve, which
				// move after updates and reboots, with access denied rather than in use.
				if (e.SocketErrorCode == SocketError.AccessDenied)
				{
					PreviewLog.Error("This machine does not let fuse-preview use port " + connection.ProxyPort + " or " + connection.HostPort
						+ (OperatingSystem.IsWindows()
							? "; Windows may have reserved it (see: netsh int ipv4 show excludedportrange protocol=tcp)."
							: "."));
					PreviewLog.Error("Pass --port with a different number.");
					return 1;
				}
				PreviewLog.Error("Port " + connection.ProxyPort + " or " + connection.HostPort + " is already in use, probably by another fuse-preview.");
				PreviewLog.Error("Stop it, or pass --port with a different number.");
				return 1;
			}
			catch
			{
				server?.Dispose();
				proxy?.Dispose();
				throw;
			}

			if (buildOnly)
			{
				using (proxy)
				using (server)
					return server.AllBuilt.Result ? 0 : 1;
			}

			// Disposed after the servers, so a process that is being ended waits for them.
			using (var stop = new StopSignal())
			using (proxy)
			using (server)
			{
				PreviewLog.Info("Proxy listening on port " + connection.ProxyPort + ", host on " + connection.HostPort
					+ (connection.Lan ? " on every network" : " on this machine only") + " (Ctrl+C to stop)");

				if (connection.Lan)
					DescribeLan(connection);

				if (qr)
					server.AllBuilt.ContinueWith(built =>
					{
						if (built.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && built.Result)
							PrintQrCode(connection, projectPath, qrInvert);
					});

				PreviewLog.Info("Dashboard (memory, frame rate, log): " + PreviewLog.Link(server.Dashboard.Url));

				if (!Console.IsInputRedirected)
				{
					PreviewLog.Info("Press r to restart the apps, b to rebuild them, m to open the developer menu, d for design mode, w for the dashboard, h for more.");
					new Thread(() => ReadKeys(server)) { IsBackground = true }.Start();
				}
				else
					PreviewLog.Info("Key commands are off because input is not a terminal"
						+ (OperatingSystem.IsWindows() ? " (in Git Bash, run fuse-preview through winpty, or use Windows Terminal)." : "."));

				stop.Wait();
			}

			return 0;
		}

		// For a preview app installed already to scan, to find this machine on the network.
		static void PrintQrCode(PreviewConnection connection, string projectPath, bool invert)
		{
			var hosts = connection.LanAddresses().Select(a => a.ToString()).ToArray();
			if (hosts.Length == 0)
			{
				PreviewLog.Error("No network address found for this machine, so there is no QR code to scan.");
				return;
			}

			var link = new PreviewLink(PreviewLink.ProjectName(projectPath), connection.ProxyPort, hosts).ToString();
			PreviewLog.Info("In the preview app on your device, on the same network, tap Scan QR code and scan this:"
				+ Environment.NewLine + QrCode.Draw(link, PreviewLog.IsTerminal, invert) + link);
		}

		// Devices on Wi-Fi need one of these addresses, and the ports open in the firewall.
		static void DescribeLan(PreviewConnection connection)
		{
			var addresses = connection.LanAddresses();
			PreviewLog.Info(addresses.Count == 0
				? "No network address found for this machine, so devices on Wi-Fi cannot reach it."
				: "Devices on the network reach this machine at " + string.Join(", ", addresses) + ".");

			var hint = FirewallHint(connection.ProxyPort, OperatingSystem.IsWindows(), OperatingSystem.IsLinux());
			if (hint != null)
				PreviewLog.Info(hint);
		}

		// Windows Defender Firewall asks about dotnet once, often behind the terminal, and blocks
		// public networks; firewalld and ufw block unknown ports. macOS asks when an app connects.
		internal static string FirewallHint(int proxyPort, bool isWindows, bool isLinux)
		{
			if (isWindows)
				return "If a device cannot connect, allow dotnet through Windows Defender Firewall on private networks,"
					+ " and make sure this network is not set to Public.";
			if (isLinux)
				return "If a device cannot connect, open TCP ports " + proxyPort + " and " + (proxyPort + 1) + " in the firewall,"
					+ " e.g. sudo ufw allow " + proxyPort + ":" + (proxyPort + 1) + "/tcp"
					+ " or sudo firewall-cmd --add-port=" + proxyPort + "-" + (proxyPort + 1) + "/tcp.";
			return null;
		}

		// Stops the preview on Ctrl+C, and also when the terminal closes or the process is told to
		// end (SIGTERM, SIGHUP, or Git Bash on Windows, which sends no Ctrl+C), so the listeners
		// and lock files are released either way.
		sealed class StopSignal : IDisposable
		{
			readonly ManualResetEventSlim _stop = new ManualResetEventSlim();
			readonly ManualResetEventSlim _stopped = new ManualResetEventSlim();
			readonly List<PosixSignalRegistration> _signals = new List<PosixSignalRegistration>();

			public StopSignal()
			{
				Console.CancelKeyPress += OnCancelKeyPress;
				AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
				foreach (var signal in new[] { PosixSignal.SIGTERM, PosixSignal.SIGHUP })
				{
					try
					{
						_signals.Add(PosixSignalRegistration.Create(signal, OnSignal));
					}
					catch (PlatformNotSupportedException) { }
				}
			}

			public void Wait() => _stop.Wait();

			void OnCancelKeyPress(object sender, ConsoleCancelEventArgs e)
			{
				e.Cancel = true;
				_stop.Set();
			}

			void OnSignal(PosixSignalContext context)
			{
				context.Cancel = true;
				_stop.Set();
				// Windows ends the process when a close or shutdown handler returns.
				if (OperatingSystem.IsWindows())
					_stopped.Wait(TimeSpan.FromSeconds(5));
			}

			// The process ends when this returns, so let the servers shut down first.
			void OnProcessExit(object sender, EventArgs e)
			{
				_stop.Set();
				_stopped.Wait(TimeSpan.FromSeconds(5));
			}

			public void Dispose()
			{
				_stopped.Set();
				Console.CancelKeyPress -= OnCancelKeyPress;
				AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
				foreach (var signal in _signals)
					signal.Dispose();
			}
		}

		// Single-key commands typed in the terminal while the preview runs.
		static void ReadKeys(SimulatorServer server)
		{
			while (true)
			{
				ConsoleKeyInfo key;
				try
				{
					key = Console.ReadKey(intercept: true);
				}
				catch (InvalidOperationException)
				{
					return; // No terminal to read from.
				}

				switch (char.ToLowerInvariant(key.KeyChar))
				{
					case 'r':
						Report("Restarting", server.Broadcast(new PreviewCommand(PreviewCommand.Restart)));
						break;
					case 'b':
						server.Rebuild();
						break;
					case 'm':
						Report("Opening the developer menu on", server.Broadcast(new PreviewCommand(PreviewCommand.OpenMenu)));
						break;
					case 'd':
						var on = server.ToggleDesignMode(out var apps);
						PreviewLog.Info(on
							? "Design mode on: the apps ignore touches and outline what 'fuse-preview highlight' or an editor points at."
								+ (apps == 0 ? " No app is connected yet; apps that connect start in design mode." : "")
								+ " Press d to leave."
							: "Design mode off.");
						break;
					case 'l':
						ToggleTool(server, PreviewCommand.Bounds);
						break;
					case 'p':
						ToggleTool(server, PreviewCommand.Performance);
						break;
					case 't':
						ToggleTool(server, PreviewCommand.Triggers);
						break;
					case 'n':
						ToggleTool(server, PreviewCommand.Network);
						break;
					case 'w':
						PreviewLog.Info("Opening the dashboard: " + PreviewLog.Link(server.Dashboard.Url));
						server.Dashboard.Open();
						break;
					case 'h':
					case '?':
						PreviewLog.Info("r  restart the apps from a clean state, without rebuilding");
						PreviewLog.Info("b  rebuild the app and install it again, as when its code changes");
						PreviewLog.Info("m  open the developer menu in the apps: the debugging aids, the elements, a JavaScript console");
						PreviewLog.Info("d  design mode on or off: the apps ignore touches and outline the UX an editor points at");
						PreviewLog.Info("l  layout bounds on or off: every element outlined");
						PreviewLog.Info("p  a frame rate counter on or off");
						PreviewLog.Info("t  log the triggers that turn on and off");
						PreviewLog.Info("n  log the network requests");
						PreviewLog.Info("w  open the dashboard in the browser: memory, frame rate and elements over time, and the log");
						PreviewLog.Info("h  show this help");
						PreviewLog.Info("Ctrl+C  stop fuse-preview");
						break;
				}
			}
		}

		static void ToggleTool(SimulatorServer server, string tool)
		{
			var on = server.ToggleTool(tool, out var apps);
			PreviewLog.Info(Tools.Describe(tool) + (on ? " on" : " off") + (apps == 0 && on ? "; apps that connect get it too." : "."));
		}

		static void Report(string action, int apps)
		{
			PreviewLog.Info(apps == 0
				? "No app is connected yet."
				: action + " " + apps + (apps == 1 ? " app" : " apps") + ".");
		}

		// iOS devices reach this machine over Wi-Fi. Everything else reaches it on loopback:
		// simulators share its network, and Android devices and emulators get the ports
		// reversed with adb.
		public static bool NeedsLan(IEnumerable<string> targets) => targets.Contains("ios");

		// With --lan the servers listen on every address, which macOS allows even when another
		// program listens on 127.0.0.1 alone. The apps connect through loopback and would reach
		// that program instead, so make sure loopback is free too.
		static void EnsureLoopbackFree(int port)
		{
			var listener = new TcpListener(IPAddress.Loopback, port) { ExclusiveAddressUse = true };
			listener.Start();
			listener.Stop();
		}

		// On Windows the Android Gradle Plugin rejects project paths with non-ASCII characters,
		// and cmd.exe reads the build.bat uno writes in the OEM code page, so such paths in it
		// are mangled. Both fail with errors that do not say why.
		internal static IEnumerable<string> NonAsciiBuildPaths(bool isWindows, params string[] paths)
		{
			if (!isWindows)
				return Enumerable.Empty<string>();
			return paths.Where(p => !string.IsNullOrEmpty(p) && p.Any(c => c > 0x7F)).Distinct();
		}

		static void EnsureEnvironment(string target)
		{
			if (IsAndroid(target))
				Launch.Android.EnsureEnvironment();
			else if (IsIos(target))
				Launch.Ios.EnsureEnvironment();
		}

		public static bool IsDesktop(string target) => target == "desktop";
		public static bool IsAndroid(string target) => target == "android" || target == "android-emu";
		public static bool IsIos(string target) => target == "ios" || target == "ios-sim";

		// iOS needs Xcode. The .NET desktop target uses the Windows app loader.
		public static IEnumerable<string> TargetsOn(bool isMacOS) => TargetsOn(isMacOS, !isMacOS && OperatingSystem.IsWindows());

		public static IEnumerable<string> TargetsOn(bool isMacOS, bool isWindows) =>
			Targets.Where(t => (isMacOS || !IsIos(t)) && (isWindows || !IsDesktop(t)));

		// Why this machine cannot preview the targets, or null if it can.
		public static string Unsupported(IEnumerable<string> targets) =>
			Unsupported(targets, OperatingSystem.IsMacOS(),
				OperatingSystem.IsLinux() && RuntimeInformation.OSArchitecture == Architecture.Arm64, OperatingSystem.IsWindows());

		// iOS builds need Xcode. The Android NDK has toolchains for macOS, Windows and Linux on
		// x86_64 only, so on Linux on ARM64 the build would fail deep inside Gradle.
		public static string Unsupported(IEnumerable<string> targets, bool isMacOS, bool isLinuxArm64) =>
			Unsupported(targets, isMacOS, isLinuxArm64, !isMacOS && !isLinuxArm64 && OperatingSystem.IsWindows());

		public static string Unsupported(IEnumerable<string> targets, bool isMacOS, bool isLinuxArm64, bool isWindows)
		{
			if (!isWindows && targets.Any(IsDesktop))
				return "The desktop preview needs Windows and the .NET Desktop Runtime.";

			var ios = targets.Where(IsIos).ToList();
			if (!isMacOS && ios.Count > 0)
				return string.Join(" and ", ios) + (ios.Count == 1 ? " needs" : " need") + " macOS with Xcode"
					+ (isLinuxArm64 ? "." : "; on " + HostName() + ", preview with android or android-emu.");

			if (isLinuxArm64 && targets.Any(IsAndroid))
				return "The Android NDK has no toolchain for Linux on ARM64, so android and android-emu cannot be built here."
					+ " Use an x86_64 Linux, Windows or macOS machine.";

			return null;
		}

		// For messages shown off macOS.
		static string HostName() =>
			OperatingSystem.IsWindows() ? "Windows"
			: OperatingSystem.IsLinux() ? "Linux"
			: "this system";

		// Targets that install the same app share a build, and its directory under build/preview.
		internal static string BuildName(string target) => target == "android-emu" ? "android" : target;

		internal static Uno.Build.BuildTarget TargetFor(string target)
		{
			switch (target)
			{
				case "desktop": return PreviewTarget.Desktop;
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

		// The app a build for target left in its output directory.
		internal static string FindArtifact(string root, string target)
		{
			if (!Directory.Exists(root))
				return null;

			// Use Uno's product, which respects the project name override. Another
			// .exe.dll in the output directory can be left over from an older build.
			if (IsDesktop(target))
			{
				var build = new Uno.Build.BuildFile(root);
				if (!build.Exists)
					return null;
				build.Load();
				var product = build.Product;
				if (string.IsNullOrEmpty(product) || Path.GetFileName(product) != product
					|| !product.EndsWith(".exe.dll", StringComparison.OrdinalIgnoreCase))
					return null;
				var path = Path.Combine(root, product);
				return File.Exists(path) ? path : null;
			}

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
