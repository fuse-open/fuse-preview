using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// Entry point for the CLI: hosts the preview of one project on one or more targets, and
	// hands each successful build to the caller, which installs it.
	public static class PreviewRunner
	{
		public static readonly string[] Targets = { "android", "android-emu", "ios", "ios-sim" };

		// Starts the proxy the preview apps connect to, registers this project with it, builds
		// for each target, and waits for Ctrl+C. onBuilt gets each target and its app. With
		// buildOnly it returns once every target is built instead. With lan, apps on other
		// machines can connect too. With rebuild, the app is built and installed again when its
		// code changes. Returns the exit code.
		public static int StartHost(int port, string projectPath, IReadOnlyList<string> targets,
			Action<string, string> onBuilt = null, bool buildOnly = false, IReadOnlyList<string> defines = null,
			bool lan = false, bool rebuild = true)
		{
			defines = defines ?? new string[0];
			var connection = new PreviewConnection(port, lan || NeedsLan(targets), PreviewConnection.TokenFor(projectPath));

			// The builds run before anything is launched, so the toolchain paths have to be
			// in place already.
			foreach (var target in targets)
				EnsureEnvironment(target);

			ProxyServer proxy = null;
			SimulatorServer server = null;
			try
			{
				EnsureLoopbackFree(port);
				EnsureLoopbackFree(port + 1);
				proxy = ProxyServer.Start(PreviewLog.Info, connection);
				server = new SimulatorServer(connection, projectPath, "dev", targets, onBuilt, defines, rebuild && !buildOnly);
			}
			catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
			{
				PreviewLog.Error("Port " + port + " or " + (port + 1) + " is already in use, probably by another fuse-preview.");
				PreviewLog.Error("Stop it, or pass --port with a different number.");
				server?.Dispose();
				proxy?.Dispose();
				return 1;
			}

			using (proxy)
			using (server)
			{
				proxy.AddProject(port + 1, "", projectPath, defines.ToArray());

				if (buildOnly)
					return server.AllBuilt.Result ? 0 : 1;

				PreviewLog.Info("Proxy listening on port " + port + ", host on " + (port + 1)
					+ (connection.Lan ? " on every network" : " on this machine only") + " (Ctrl+C to stop)");

				if (!Console.IsInputRedirected)
				{
					PreviewLog.Info("Press r to restart the apps, b to rebuild them, m to open the developer menu, h for help.");
					new Thread(() => ReadKeys(server)) { IsBackground = true }.Start();
				}

				using (var stop = new ManualResetEventSlim())
				{
					Console.CancelKeyPress += (s, e) => { e.Cancel = true; stop.Set(); };
					stop.Wait();
				}
			}

			return 0;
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
					case 'h':
					case '?':
						PreviewLog.Info("r  restart the apps from a clean state, without rebuilding");
						PreviewLog.Info("b  rebuild the app and install it again, as when its code changes");
						PreviewLog.Info("m  open the developer menu in the apps");
						PreviewLog.Info("h  show this help");
						PreviewLog.Info("Ctrl+C  stop fuse-preview");
						break;
				}
			}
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

		static void EnsureEnvironment(string target)
		{
			if (IsAndroid(target))
				Launch.Android.EnsureEnvironment();
			else if (IsIos(target))
				Launch.Ios.EnsureEnvironment();
		}

		public static bool IsAndroid(string target) => target == "android" || target == "android-emu";
		public static bool IsIos(string target) => target == "ios" || target == "ios-sim";

		// Targets that install the same app share a build, and its directory under build/preview.
		internal static string BuildName(string target) => target == "android-emu" ? "android" : target;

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

		// The app a build for target left in its output directory.
		internal static string FindArtifact(string root, string target)
		{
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
