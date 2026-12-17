using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Fuse.Preview;
using Outracks.Simulator.Protocol;

namespace FusePreview.Cli
{
	static class Program
	{
		static int Main(string[] args)
		{
			// The Windows console defaults to the OEM code page, which turns project paths and
			// device logs outside it into '?'. SetConsoleOutputCP changes the console shared with
			// the parent shell, so the old code page is put back on exit. A process started
			// without a console has none to change.
			Encoding previous = null;
			if (OperatingSystem.IsWindows())
			{
				try
				{
					previous = Console.OutputEncoding;
					Console.OutputEncoding = new UTF8Encoding(false);
				}
				catch (IOException)
				{
					previous = null;
				}
			}

			try
			{
				return RunMain(args);
			}
			finally
			{
				if (previous != null)
				{
					try { Console.OutputEncoding = previous; }
					catch (IOException) { }
				}
			}
		}

		static int RunMain(string[] args)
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

			if (args.Length == 1 && args[0] == "lsp")
				return LanguageServer.Run();

			if (args[0] == "mcp" && args.Length <= 2)
				return McpServer.Run(args, Version);

			if (ControlOptions.IsControlCommand(args))
				return RunControl(args);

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
				PreviewLog.Verbose = true;

			var project = ProjectLocator.Find(options.Project, Directory.GetCurrentDirectory(), out var error);
			if (project == null)
			{
				Console.Error.WriteLine(error);
				return 1;
			}

			Console.WriteLine("fuse-preview " + string.Join(" ", options.Targets));
			Console.WriteLine("  project : " + project);
			Console.WriteLine("  port    : " + options.Port);
			Console.WriteLine("  launch  : " + (options.BuildOnly ? "no (build only)" : options.Launch ? (options.Headless ? "yes (headless desktop)" : "yes") : "no"));
			if (options.Defines.Count > 0)
				Console.WriteLine("  defines : " + string.Join(" ", options.Defines));
			Console.WriteLine("  rebuild : " + (options.Rebuild ? "when code changes (b to rebuild now)" : "no (b to rebuild)"));
			Console.WriteLine("  network : " + (options.Lan || PreviewRunner.NeedsLan(options.Targets)
				? "this machine and the local network"
				: "this machine only (--lan for devices on Wi-Fi)"));
			Console.WriteLine();

			UnoVersionCheck.WarnIfDifferent(Path.GetDirectoryName(project));

			using var desktop = new Fuse.Preview.Launch.Desktop();
			Action<string, string> launch = null;
			if (options.Launch)
				launch = (target, artifact) =>
				{
					var device = options.DeviceFor(target);
					if (PreviewRunner.IsDesktop(target))
						desktop.Launch(artifact, options.Headless);
					else if (PreviewRunner.IsAndroid(target))
						Fuse.Preview.Launch.Android.Launch(
							project, artifact, options.Port, device, target == "android-emu", options.Avd,
							hardwareOnly: target == "android" && options.Targets.Contains("android-emu"),
							tablet: options.Tablet);
					else
						Fuse.Preview.Launch.Ios.Launch(artifact, device, target == "ios-sim", options.Tablet);
				};

			// The server builds each target; each app is installed as soon as its build is done.
			return PreviewRunner.StartHost(options.Port, project, options.Targets, launch, options.BuildOnly, options.Defines, options.Lan, options.Rebuild, options.Qr, options.QrInvert);
		}

		// Sends one command to the running preview and prints its answer.
		static int RunControl(string[] args)
		{
			ControlOptions options;
			try
			{
				options = ControlOptions.Parse(args);
			}
			catch (UsageException e)
			{
				Console.Error.WriteLine(e.Message);
				Console.Error.WriteLine("Run 'fuse-preview --help' for usage.");
				return 1;
			}

			var currentDirectory = Directory.GetCurrentDirectory();
			string file = null;
			if (options.File != null)
			{
				file = Path.GetFullPath(options.File, currentDirectory);
				if (!File.Exists(file))
				{
					Console.Error.WriteLine("'" + file + "' does not exist.");
					return 1;
				}
			}

			// An editor may run this from anywhere, so a file finds its own project.
			var searchFrom = options.Project == null && file != null ? Path.GetDirectoryName(file) : currentDirectory;
			var project = ProjectLocator.Find(options.Project, searchFrom, out var error);
			if (project == null)
			{
				Console.Error.WriteLine(error);
				return 1;
			}

			try
			{
				using (var client = PreviewControlClient.Connect(project))
				{
					if (options.Command == ControlOptions.Tree || options.Command == ControlOptions.Inspect
						|| options.Command == ControlOptions.JavaScript || options.Command == ControlOptions.Stats)
						return AppViews.Run(client, options, file, project);

					if (options.IsTool)
					{
						var answer = client.Send(new PreviewCommand(options.Command
							+ (options.DesignOn ? PreviewCommand.OnSuffix : PreviewCommand.OffSuffix)));
						(answer.Succeeded ? Console.Out : Console.Error).WriteLine(answer.Message);
						return answer.Succeeded ? 0 : 1;
					}

					var reply = options.Command == ControlOptions.Design ? client.SetDesignMode(options.DesignOn)
						: options.Clear ? client.ClearHighlight()
						: client.Highlight(file, options.Line);

					(reply.Succeeded ? Console.Out : Console.Error).WriteLine(reply.Message);
					return reply.Succeeded ? 0 : 1;
				}
			}
			catch (PreviewControlException e)
			{
				Console.Error.WriteLine(e.Message);
				return 1;
			}
		}

		static string Version =>
			typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
			?? typeof(Program).Assembly.GetName().Version.ToString();

		static void Usage()
		{
			var mac = OperatingSystem.IsMacOS();
			Console.WriteLine("Usage: fuse-preview <target>... [project] [options]");
			Console.WriteLine("       fuse-preview highlight <file>:<line> [project]");
			Console.WriteLine("       fuse-preview highlight --clear [project]");
			Console.WriteLine("       fuse-preview design on|off [project]");
			Console.WriteLine("       fuse-preview tree [--all] [--json] [project]");
			Console.WriteLine("       fuse-preview inspect <place>|<file>:<line> [--json] [project]");
			Console.WriteLine("       fuse-preview js [code] [--project <project>]");
			Console.WriteLine("       fuse-preview bounds|perf|triggers|network on|off [project]");
			Console.WriteLine("       fuse-preview stats [project]");
			Console.WriteLine("       fuse-preview lsp");
			Console.WriteLine("       fuse-preview mcp [project]");
			Console.WriteLine();
			Console.WriteLine("Targets (give several to preview on all of them at once):");
			Console.WriteLine("  desktop      preview in a local window (Windows only, .NET Desktop Runtime)");
			Console.WriteLine("  android      preview on a device, or the only emulator attached");
			Console.WriteLine("  android-emu  preview on an emulator, starting one if none is running");
			Console.WriteLine("  ios          preview on an iOS device (macOS only; needs --device)");
			Console.WriteLine("  ios-sim      preview on the iOS simulator (macOS only)");
			Console.WriteLine();
			Console.WriteLine("project is a .unoproj or its directory. Without it, the .unoproj in the");
			Console.WriteLine("current directory or the closest parent directory is used.");
			Console.WriteLine();
			if (OperatingSystem.IsWindows())
				Console.WriteLine("Example: fuse-preview desktop");
			Console.WriteLine("Example: fuse-preview android " + (mac ? "ios-sim" : "android-emu"));
			Console.WriteLine();
			Console.WriteLine("Options:");
			Console.WriteLine("  --port <n>              proxy port; the host uses the next one (default " + Options.DefaultPort + ")");
			Console.WriteLine("  --device <serial|name>  install on this device or simulator (default: the only one)");
			Console.WriteLine("  --device <target>=<id>  the same for one of several targets; repeat for others");
			Console.WriteLine("  --avd <name>            emulator to start for android-emu (default: the first AVD)");
			Console.WriteLine("  --headless              hide the desktop preview window (with desktop)");
			Console.WriteLine("  --no-launch             build and host, but do not install or launch the app");
			if (mac)
			{
				Console.WriteLine("  --tablet                preview on an iPad simulator (ios-sim) or a tablet emulator");
				Console.WriteLine("                          (android-emu, which makes one if there is none)");
			}
			else
			{
				Console.WriteLine("  --tablet                preview on a tablet emulator (android-emu, which makes one");
				Console.WriteLine("                          if there is none)");
			}
			Console.WriteLine("  --no-rebuild            do not rebuild and reinstall the app when its code (.uno,");
			Console.WriteLine("                          native code, .unoproj) changes; press b to rebuild");
			Console.WriteLine("  --qr                    only compile and host, and show a QR code that the preview app");
			Console.WriteLine("                          installed already scans to connect over the network (Scan QR");
			Console.WriteLine("                          code); implies --lan and --no-launch, and --no-rebuild");
			Console.WriteLine("  --qr-invert             --qr with the code white on black; some scanners cannot read it");
			Console.WriteLine("  --lan                   let apps connect over the network, e.g. an Android device on");
			Console.WriteLine("                          Wi-Fi" + (mac ? " (the ios target always does)" : ""));
			Console.WriteLine("  --build-only            build each target, then exit (non-zero if a build failed)");
			Console.WriteLine("  -D<NAME>                build with this define, like 'uno build -D', e.g.");
			Console.WriteLine("                          -DENABLE_IMPLICIT_GRAPHICSVIEW to render with OpenGL");
			Console.WriteLine("  -v, --verbose           show tool commands, protocol messages and stack traces");
			Console.WriteLine("  --version               show the fuse-preview and uno versions");
			Console.WriteLine("  -h, --help              show this help");
			Console.WriteLine();
			Console.WriteLine("Commands for a preview that is running, e.g. from another terminal or an editor:");
			Console.WriteLine("  highlight <file>:<line>  in design mode, outline in the apps what that line of UX");
			Console.WriteLine("                           made; file:line:column works too");
			Console.WriteLine("  highlight --clear        remove the outline");
			Console.WriteLine("  design on|off            design mode, as with the d key: the apps ignore touches");
			Console.WriteLine("                           and show the outline");
			Console.WriteLine("  tree                     the running app's elements, with their size, UX file and line,");
			Console.WriteLine("                           and place (e.g. [0/2/1]); --all adds triggers and the like");
			Console.WriteLine("  inspect <place>          one element's layout and look, and its data context; or the");
			Console.WriteLine("                           first element made from <file>:<line>");
			Console.WriteLine("  js [code]                run JavaScript in the app and print the result; without code,");
			Console.WriteLine("                           a prompt for one line after another");
			Console.WriteLine("  bounds on|off            outline every element in the apps (l in the preview terminal)");
			Console.WriteLine("  perf on|off              a frame rate counter in the apps (p)");
			Console.WriteLine("  triggers on|off          log the triggers that turn on and off, e.g. WhileTrue (t)");
			Console.WriteLine("  network on|off           log the apps' network requests (n)");
			Console.WriteLine("  stats                    frame rate, slow frames and element count, over two seconds");
			Console.WriteLine("  lsp                      a language server for editors: the outline follows the");
			Console.WriteLine("                           cursor in UX files (see the README)");
			Console.WriteLine("  mcp                      a Model Context Protocol server for AI agents: screenshots,");
			Console.WriteLine("                           the element tree, taps, typing, JavaScript, the log and problems");
			Console.WriteLine("Without project, the file's project is used, or the one in the current directory.");
		}
	}
}
