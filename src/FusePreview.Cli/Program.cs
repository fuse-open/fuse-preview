using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Fuse.Preview;

namespace FusePreview.Cli
{
	static class Program
	{
		static int Main(string[] args)
		{
			if (args.Length == 0 || args.Contains("-h") || args.Contains("--help"))
			{
				Usage();
				return args.Length == 0 ? 1 : 0;
			}

			if (args.Contains("--version"))
			{
				Console.WriteLine("fuse-preview " + Version);
				Console.WriteLine("uno " + UnoVersionCheck.CompilerVersion + " (bundled compiler)");
				return 0;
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

			var project = ProjectLocator.Find(options.Project, Directory.GetCurrentDirectory(), out var error);
			if (project == null)
			{
				Console.Error.WriteLine(error);
				return 1;
			}

			Console.WriteLine("fuse-preview " + string.Join(" ", options.Targets));
			Console.WriteLine("  project : " + project);
			Console.WriteLine("  port    : " + options.Port);
			Console.WriteLine("  launch  : " + (options.BuildOnly ? "no (build only)" : options.Launch ? "yes" : "no"));
			if (options.Defines.Count > 0)
				Console.WriteLine("  defines : " + string.Join(" ", options.Defines));
			Console.WriteLine("  rebuild : " + (options.Rebuild ? "when code changes (b to rebuild now)" : "no (b to rebuild)"));
			Console.WriteLine("  network : " + (options.Lan || PreviewRunner.NeedsLan(options.Targets)
				? "this machine and the local network"
				: "this machine only (--lan for devices on Wi-Fi)"));
			Console.WriteLine();

			UnoVersionCheck.WarnIfDifferent(Path.GetDirectoryName(project));

			Action<string, string> launch = null;
			if (options.Launch)
				launch = (target, artifact) =>
				{
					var device = options.DeviceFor(target);
					if (PreviewRunner.IsAndroid(target))
						Fuse.Preview.Launch.Android.Launch(
							project, artifact, options.Port, device, target == "android-emu", options.Avd,
							hardwareOnly: target == "android" && options.Targets.Contains("android-emu"),
							tablet: options.Tablet);
					else
						Fuse.Preview.Launch.Ios.Launch(artifact, device, target == "ios-sim", options.Tablet);
				};

			// The server builds each target; each app is installed as soon as its build is done.
			return PreviewRunner.StartHost(options.Port, project, options.Targets, launch, options.BuildOnly, options.Defines, options.Lan, options.Rebuild);
		}

		static string Version =>
			typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
			?? typeof(Program).Assembly.GetName().Version.ToString();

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
			Console.WriteLine("  --port <n>              proxy port; the host uses the next one (default " + Options.DefaultPort + ")");
			Console.WriteLine("  --device <serial|name>  install on this device or simulator (default: the only one)");
			Console.WriteLine("  --device <target>=<id>  the same for one of several targets; repeat for others");
			Console.WriteLine("  --avd <name>            emulator to start for android-emu (default: the first AVD)");
			Console.WriteLine("  --no-launch             build and host, but do not install the app");
			Console.WriteLine("  --tablet                preview on an iPad simulator (ios-sim) or a tablet emulator");
			Console.WriteLine("                          (android-emu, which makes one if there is none)");
			Console.WriteLine("  --no-rebuild            do not rebuild and reinstall the app when its code (.uno,");
			Console.WriteLine("                          native code, .unoproj) changes; press b to rebuild");
			Console.WriteLine("  --lan                   let apps connect over the network, e.g. an Android device on");
			Console.WriteLine("                          Wi-Fi (the ios target always does)");
			Console.WriteLine("  --build-only            build each target, then exit (non-zero if a build failed)");
			Console.WriteLine("  -D<NAME>                build with this define, like 'uno build -D', e.g.");
			Console.WriteLine("                          -DENABLE_IMPLICIT_GRAPHICSVIEW to render with OpenGL");
			Console.WriteLine("  -v, --verbose           show tool commands, protocol messages and stack traces");
			Console.WriteLine("  --version               show the fuse-preview and uno versions");
			Console.WriteLine("  -h, --help              show this help");
		}
	}
}
