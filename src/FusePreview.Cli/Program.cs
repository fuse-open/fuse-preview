using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fuse.Preview;

namespace FusePreview.Cli
{
	static class Program
	{
		const int DefaultPort = ProxyServer.DefaultPort;

		static int Main(string[] args)
		{
			if (args.Length == 0 || args.Contains("-h") || args.Contains("--help"))
			{
				Usage();
				return args.Length == 0 ? 1 : 0;
			}

			Options options;
			try
			{
				options = Options.Parse(args);
			}
			catch (UsageException e)
			{
				Console.Error.WriteLine(e.Message);
				Console.Error.WriteLine("Run 'fuse-preview --help' for usage.");
				return 1;
			}

			if (options.Verbose)
			{
				PreviewLog.Verbose = true;
				// The UX compiler reads this too, and does not know about PreviewLog.
				Environment.SetEnvironmentVariable("FUSE_PREVIEW_DEBUG", "1");
			}

			var project = FindProject(options.Project);
			if (project == null)
				return 1;

			Console.WriteLine("fuse-preview " + string.Join(" ", options.Targets));
			Console.WriteLine("  project : " + project);
			Console.WriteLine("  port    : " + options.Port);
			Console.WriteLine("  launch  : " + (options.Launch ? "yes" : "no"));
			Console.WriteLine();

			Action<string, string> launch = null;
			if (options.Launch)
				launch = (target, artifact) =>
				{
					var device = options.DeviceFor(target);
					if (PreviewRunner.IsAndroid(target))
						Fuse.Preview.Launch.Android.Launch(
							project, artifact, options.Port, device, target == "android-emu", options.Avd,
							hardwareOnly: target == "android" && options.Targets.Contains("android-emu"));
					else
						Fuse.Preview.Launch.Ios.Launch(artifact, device, target == "ios-sim");
				};

			// The server builds each target; each app is installed as soon as its build is done.
			PreviewRunner.StartHost(options.Port, project, options.Targets, launch);
			return 0;
		}

		// A path names a .unoproj or the directory holding one. Without one, the project is
		// the one in the current directory, or the closest parent that has one, so the
		// preview can be started from anywhere inside the project.
		static string FindProject(string path)
		{
			// The host makes file paths relative to the project directory, which needs an absolute path.
			if (path != null)
			{
				path = Path.GetFullPath(path);

				if (File.Exists(path))
					return path;

				if (!Directory.Exists(path))
				{
					Console.Error.WriteLine("'" + path + "' does not exist.");
					return null;
				}

				return SingleProjectIn(path, explicitly: true);
			}

			for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir != null; dir = dir.Parent)
			{
				if (dir.GetFiles("*.unoproj").Length > 0)
					return SingleProjectIn(dir.FullName, explicitly: false);
			}

			Console.Error.WriteLine("No .unoproj found in '" + Directory.GetCurrentDirectory() + "' or its parents.");
			return null;
		}

		static string SingleProjectIn(string dir, bool explicitly)
		{
			var projects = Directory.GetFiles(dir, "*.unoproj");
			if (projects.Length == 1)
				return projects[0];

			Console.Error.WriteLine(projects.Length == 0
				? "No .unoproj found in '" + dir + "'."
				: "More than one .unoproj in '" + dir + "', pass the one to preview:");
			foreach (var p in projects)
				Console.Error.WriteLine("  " + Path.GetFileName(p));

			if (!explicitly)
				Console.Error.WriteLine("(found while looking for a project from '" + Directory.GetCurrentDirectory() + "')");

			return null;
		}

		static void Usage()
		{
			Console.WriteLine("Usage: fuse-preview <target>... [project] [options]");
			Console.WriteLine();
			Console.WriteLine("Targets (give several to preview on all of them at once):");
			Console.WriteLine("  android      preview on a device, or the only emulator attached");
			Console.WriteLine("  android-emu  preview on an emulator, starting one if none is running");
			Console.WriteLine("  ios          preview on an iOS device (needs --device)");
			Console.WriteLine("  ios-sim      preview on the iOS simulator");
			Console.WriteLine();
			Console.WriteLine("project is a .unoproj or its directory. Without it, the .unoproj in the");
			Console.WriteLine("current directory or the closest parent directory is used.");
			Console.WriteLine();
			Console.WriteLine("Example: fuse-preview android ios-sim");
			Console.WriteLine();
			Console.WriteLine("Options:");
			Console.WriteLine("  --port <n>              proxy port; the host uses the next one (default " + DefaultPort + ")");
			Console.WriteLine("  --device <serial|name>  install on this device or simulator (default: the only one)");
			Console.WriteLine("  --device <target>=<id>  the same for one of several targets; repeat for others");
			Console.WriteLine("  --avd <name>            emulator to start for android-emu (default: the first AVD)");
			Console.WriteLine("  --no-launch             build and host, but do not install the app");
			Console.WriteLine("  -v, --verbose           show tool commands, protocol messages and stack traces");
			Console.WriteLine("  -h, --help              show this help");
		}

		class Options
		{
			public readonly List<string> Targets = new List<string>();
			public string Project;
			public int Port = DefaultPort;
			public string Avd;
			public bool Launch = true;
			public bool Verbose;

			// --device values by target; the key null is a plain --device <id>.
			readonly Dictionary<string, string> _devices = new Dictionary<string, string>();

			public string DeviceFor(string target)
			{
				return _devices.TryGetValue(target, out var device) ? device : null;
			}

			public static Options Parse(string[] args)
			{
				var options = new Options();

				// Targets come first; the first argument that is not one is the project or an option.
				var i = 0;
				for (; i < args.Length && PreviewRunner.Targets.Contains(args[i]); ++i)
				{
					// 'fuse-preview ios-sim ios' used to mean the project in ./ios.
					if (i > 0 && Directory.Exists(args[i]))
						throw new UsageException("'" + args[i] + "' is both a target and a folder here; to preview the folder, write ./" + args[i] + ".");
					if (!options.Targets.Contains(args[i]))
						options.Targets.Add(args[i]);
				}

				if (options.Targets.Count == 0)
					throw new UsageException("Unknown preview target '" + args[0] + "', expected one of: " + string.Join(", ", PreviewRunner.Targets) + ".");

				string plainDevice = null;

				for (; i < args.Length; ++i)
				{
					var arg = args[i];
					switch (arg)
					{
						case "--port":
							var port = Value(args, ref i);
							if (!int.TryParse(port, out options.Port) || options.Port < 1 || options.Port > 65534)
								throw new UsageException("--port expects a number from 1 to 65534, got '" + port + "'.");
							break;
						case "--device":
							var device = Value(args, ref i);
							var eq = device.IndexOf('=');
							var forTarget = eq > 0 ? device.Substring(0, eq) : null;
							if (forTarget != null && PreviewRunner.Targets.Contains(forTarget))
							{
								if (!options.Targets.Contains(forTarget))
									throw new UsageException("--device " + device + " names " + forTarget + ", which is not being previewed.");
								options._devices[forTarget] = device.Substring(eq + 1);
							}
							else
								plainDevice = device;
							break;
						case "--avd":
							options.Avd = Value(args, ref i);
							break;
						case "--no-launch":
							options.Launch = false;
							break;
						case "-v":
						case "--verbose":
							options.Verbose = true;
							break;
						default:
							if (arg.StartsWith("-"))
								throw new UsageException("Unknown option '" + arg + "'.");
							if (options.Project != null)
								throw new UsageException("Only one project can be previewed, got '" + options.Project + "' and '" + arg + "'.");
							options.Project = arg;
							break;
					}
				}

				if (plainDevice != null)
				{
					if (options.Targets.Count > 1)
						throw new UsageException("With several targets, say which one a device is for: --device <target>=" + plainDevice + ".");
					options._devices[options.Targets[0]] = plainDevice;
				}

				return options;
			}

			static string Value(string[] args, ref int i)
			{
				// No option value starts with '-', so a flag here means the value was left out.
				if (i + 1 >= args.Length || args[i + 1].StartsWith("-"))
					throw new UsageException(args[i] + " expects a value.");
				return args[++i];
			}
		}

		class UsageException : Exception
		{
			public UsageException(string message) : base(message) { }
		}
	}
}
