using System;
using System.IO;

namespace FusePreview.Cli
{
	static class Program
	{
		const int DefaultPort = Fuse.Preview.ProxyServer.DefaultPort;

		static int Main(string[] args)
		{
			if (args.Length == 0 || args[0] == "-h" || args[0] == "--help")
			{
				Usage();
				return args.Length == 0 ? 1 : 0;
			}

			var target = args[0];
			if (!IsTarget(target))
			{
				Console.Error.WriteLine("Unknown preview target '" + target + "'.");
				Usage();
				return 1;
			}

			string project = null;
			var port = DefaultPort;
			var launch = true;
			var host = false;
			string device = null;
			string avd = null;

			for (var i = 1; i < args.Length; ++i)
			{
				switch (args[i])
				{
					case "--port":
						port = int.Parse(args[++i]);
						break;
					case "--device":
						device = args[++i];
						break;
					case "--avd":
						avd = args[++i];
						break;
					case "--host":
						host = true;
						break;
					case "--no-launch":
						launch = false;
						break;
					case "-v":
					case "--verbose":
						break;
					default:
						project = args[i];
						break;
				}
			}

			project = project ?? Directory.GetCurrentDirectory();
			if (Directory.Exists(project))
			{
				var projects = Directory.GetFiles(project, "*.unoproj");
				if (projects.Length != 1)
				{
					Console.Error.WriteLine("Expected exactly one .unoproj in '" + project + "', found " + projects.Length + ".");
					return 1;
				}
				project = projects[0];
			}
			else if (!File.Exists(project))
			{
				Console.Error.WriteLine("'" + project + "' does not exist.");
				return 1;
			}

			Console.WriteLine("fuse-preview " + target);
			Console.WriteLine("  project : " + project);
			Console.WriteLine("  port    : " + port);
			Console.WriteLine("  launch  : " + (launch ? "yes" : "no"));
			Console.WriteLine();

			if (!host && launch && (target.StartsWith("android") || target.StartsWith("ios")))
			{
				// The server builds; the app is installed as soon as it has.
				Console.WriteLine();
				Fuse.Preview.PreviewRunner.StartHost(port, project, new string[0], target, artifact =>
				{
					if (target.StartsWith("android"))
						Fuse.Preview.PreviewRunner.LaunchAndroid(
							project, artifact, port, device, target == "android-emu", avd);
					else
						Fuse.Preview.PreviewRunner.LaunchIos(artifact, device, target == "ios-sim");
				});
				return 0;
			}

			if (!host)
			{
				var artifact = Fuse.Preview.PreviewRunner.Build(project, "dev", verbose: false, target);
				if (artifact == null)
					return 1;
			}

			if (host)
			{
				Console.WriteLine();
				Fuse.Preview.PreviewRunner.StartHost(port, project, new string[0], target);
				return 0;
			}

			Console.WriteLine();
			Console.WriteLine("TODO: install and launch the app, then watch for changes.");
			return 0;
		}

		static bool IsTarget(string t) =>
			t == "dotnet" || t == "android" || t == "android-emu" || t == "ios" || t == "ios-sim";

		static void Usage()
		{
			Console.WriteLine("Usage: fuse-preview <target> [project] [options]");
			Console.WriteLine();
			Console.WriteLine("Targets:");
			Console.WriteLine("  dotnet       preview locally");
			Console.WriteLine("  android      preview on a device, or the only emulator attached");
			Console.WriteLine("  android-emu  preview on an emulator, starting one if none is running");
			Console.WriteLine("  ios          preview on an iOS device");
			Console.WriteLine("  ios-sim      preview on the iOS simulator");
			Console.WriteLine();
			Console.WriteLine("Options:");
			Console.WriteLine("  --port <n>    host port (default " + DefaultPort + ")");
			Console.WriteLine("  --device <serial|name>  install on this device or simulator (default: the only one)");
			Console.WriteLine("  --avd <name>  emulator to start for android-emu (default: the first AVD)");
			Console.WriteLine("  --no-launch   build and host, but do not install the app");
			Console.WriteLine("  -v            verbose");
		}
	}
}
