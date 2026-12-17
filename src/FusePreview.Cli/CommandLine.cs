using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Fuse.Preview;

namespace FusePreview.Cli
{
	class UsageException : Exception
	{
		public UsageException(string message) : base(message) { }
	}

	// The parsed command line. Parse throws UsageException with a message for the user.
	class Options
	{
		public const int DefaultPort = ProxyServer.DefaultPort;

		public readonly List<string> Targets = new List<string>();
		public readonly List<string> Defines = new List<string>();
		public string Project;
		public int Port = DefaultPort;
		public string Avd;
		public bool Launch = true;
		public bool BuildOnly;
		public bool Lan;
		public bool Tablet;
		public bool Headless;
		public bool Rebuild = true;
		public bool Qr;
		public bool QrInvert;
		public bool Verbose;

		// --device values by target.
		readonly Dictionary<string, string> _devices = new Dictionary<string, string>();

		public string DeviceFor(string target)
		{
			return _devices.TryGetValue(target, out var device) ? device : null;
		}

		public static Options Parse(string[] args) =>
			Parse(args, OperatingSystem.IsMacOS(), OperatingSystem.IsLinux() && RuntimeInformation.OSArchitecture == Architecture.Arm64, OperatingSystem.IsWindows());

		// The host is given as parameters so the checks for other systems can be tested on a Mac.
		internal static Options Parse(string[] args, bool isMacOS, bool isLinuxArm64 = false, bool isWindows = false)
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
				throw new UsageException("Unknown preview target '" + (args.Length > 0 ? args[0] : "") + "', expected one of: " + string.Join(", ", PreviewRunner.TargetsOn(isMacOS, isWindows)) + ".");

			// Recognise platform-specific targets everywhere so the error explains what they need.
			var unsupported = PreviewRunner.Unsupported(options.Targets, isMacOS, isLinuxArm64, isWindows);
			if (unsupported != null)
				throw new UsageException(unsupported);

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
					case "--lan":
						options.Lan = true;
						break;
					case "--qr-invert":
						options.QrInvert = true;
						goto case "--qr";
					case "--qr":
						options.Qr = true;
						options.Lan = true;
						options.Launch = false;
						options.Rebuild = false;
						break;
					case "--tablet":
						options.Tablet = true;
						break;
					case "--headless":
						options.Headless = true;
						break;
					case "--no-rebuild":
						options.Rebuild = false;
						break;
					case "--build-only":
						options.BuildOnly = true;
						options.Launch = false;
						break;
					case "-v":
					case "--verbose":
						options.Verbose = true;
						break;
					case "-D":
						AddDefine(options, Value(args, ref i));
						break;
					default:
						if (arg.StartsWith("-D"))
						{
							AddDefine(options, arg.Substring(2));
							break;
						}
						if (arg.StartsWith("-"))
							throw new UsageException("Unknown option '" + arg + "'.");
						if (options.Project != null)
							throw new UsageException("Only one project can be previewed, got '" + options.Project + "' and '" + arg + "'.");
						options.Project = arg;
						break;
				}
			}

			// Only targets that pick or start a device themselves can pick a tablet.
			if (options.Tablet && !options.Targets.Contains("android-emu") && !options.Targets.Contains("ios-sim"))
				throw new UsageException(isMacOS
					? "--tablet picks an iPad simulator or a tablet emulator, so it needs ios-sim or android-emu."
					: "--tablet picks a tablet emulator, so it needs android-emu.");

			if (options.Headless && !options.Targets.Contains("desktop"))
				throw new UsageException("--headless hides the desktop preview window, so it needs the desktop target.");

			if (options.Headless && !options.Launch)
				throw new UsageException("--headless needs a running desktop app. Omit --no-launch, --build-only or --qr.");

			if (options.Targets.Contains("desktop") && options.Qr)
				throw new UsageException("--qr needs a mobile preview app and cannot be used with desktop.");

			if (options.Targets.Count == 1 && options.Targets[0] == "desktop" && options.Avd != null)
				throw new UsageException("--avd selects an Android emulator and cannot be used with desktop alone.");

			if (plainDevice != null)
			{
				if (options.Targets.Count > 1)
					throw new UsageException("With several targets, say which one a device is for: --device <target>=" + plainDevice + ".");
				options._devices[options.Targets[0]] = plainDevice;
			}

			if (options.DeviceFor("desktop") != null)
				throw new UsageException("--device cannot select a desktop. The desktop preview runs on this machine.");

			return options;
		}

		// -DNAME, as with 'uno build', e.g. -DENABLE_IMPLICIT_GRAPHICSVIEW.
		static void AddDefine(Options options, string name)
		{
			if (name.Length == 0 || !(char.IsLetter(name[0]) || name[0] == '_') || !name.All(c => char.IsLetterOrDigit(c) || c == '_'))
				throw new UsageException("-D expects a define name such as -DENABLE_IMPLICIT_GRAPHICSVIEW, got '" + name + "'.");
			if (!options.Defines.Contains(name))
				options.Defines.Add(name);
		}

		static string Value(string[] args, ref int i)
		{
			// No option value starts with '-', so a flag here means the value was left out.
			if (i + 1 >= args.Length || args[i + 1].StartsWith("-"))
				throw new UsageException(args[i] + " expects a value.");
			return args[++i];
		}
	}

	// 'fuse-preview highlight', 'design', 'tree', 'inspect', 'js', 'stats' and the debugging
	// aids, which control or ask a preview that is already running (see PreviewControlClient). Parse throws UsageException.
	class ControlOptions
	{
		public const string Highlight = "highlight";
		public const string Design = "design";
		public const string Tree = "tree";
		public const string Inspect = "inspect";
		public const string JavaScript = "js";
		public const string Stats = "stats";

		// The debugging aids, on or off like design mode.
		static readonly string[] ToolCommands = Tools.All;

		static readonly string[] Commands = new[] { Highlight, Design, Tree, Inspect, JavaScript, Stats }.Concat(ToolCommands).ToArray();

		public bool IsTool => ToolCommands.Contains(Command);

		public string Command;
		// As typed: relative to the current directory, or full.
		public string File;
		public int Line;
		public bool Clear;
		public bool DesignOn;
		public string Project;
		// tree --all, and --json for tree and inspect.
		public bool All;
		public bool Json;
		// inspect's element by its place in the tree, e.g. "0/2/1".
		public string TreePath;
		// js's code; null to read code from the terminal.
		public string Code;

		public static bool IsControlCommand(string[] args) =>
			args.Length > 0 && Commands.Contains(args[0]);

		public static ControlOptions Parse(string[] args)
		{
			var options = new ControlOptions { Command = args[0] };
			var values = new List<string>();

			for (var i = 1; i < args.Length; ++i)
			{
				var arg = args[i];
				if (arg == "--clear" && options.Command == Highlight)
					options.Clear = true;
				else if (arg == "--all" && options.Command == Tree)
					options.All = true;
				else if (arg == "--json" && (options.Command == Tree || options.Command == Inspect))
					options.Json = true;
				else if (arg == "--project" && options.Command == JavaScript)
				{
					if (i + 1 >= args.Length)
						throw new UsageException("--project expects a project.");
					options.Project = args[++i];
				}
				// JavaScript may start with '-', e.g. -1.
				else if (arg.StartsWith("-") && options.Command != JavaScript)
					throw new UsageException("Unknown option '" + arg + "' for '" + options.Command + "'.");
				else
					values.Add(arg);
			}

			if (options.Command == JavaScript)
			{
				// All of it is code, as the shell split it; the project only comes with --project.
				options.Code = values.Count > 0 ? string.Join(" ", values) : null;
				return options;
			}

			if (options.Command == Inspect)
			{
				if (values.Count == 0)
					throw new UsageException("'inspect' expects an element: its place in 'fuse-preview tree' (e.g. 0/2/1), or <file>:<line>.");
				if (values[0].All(c => char.IsDigit(c) || c == '/'))
					options.TreePath = values[0].Trim('/');
				else if (!TryParseLocation(values[0], out options.File, out options.Line))
					throw new UsageException("'inspect' expects a place in the tree (e.g. 0/2/1) or <file>:<line>, got '" + values[0] + "'.");
				values.RemoveAt(0);
			}

			if (options.Command == Design || options.IsTool)
			{
				if (values.Count == 0 || (values[0] != "on" && values[0] != "off"))
					throw new UsageException("'" + options.Command + "' expects on or off, e.g. 'fuse-preview " + options.Command + " on'.");
				options.DesignOn = values[0] == "on";
				values.RemoveAt(0);
			}
			else if (options.Command == Highlight && !options.Clear)
			{
				if (values.Count == 0)
					throw new UsageException("'highlight' expects <file>:<line>, e.g. 'fuse-preview highlight MainView.ux:12', or --clear.");
				if (!TryParseLocation(values[0], out options.File, out options.Line))
					throw new UsageException("'highlight' expects <file>:<line> with a line number from 1, got '" + values[0] + "'.");
				values.RemoveAt(0);
			}

			if (options.Clear && values.Count > 0 && TryParseLocation(values[0], out _, out _))
				throw new UsageException("'highlight --clear' takes no <file>:<line>; it clears whatever is highlighted.");

			if (values.Count > 1)
				throw new UsageException("Unexpected '" + values[1] + "'; '" + options.Command + "' takes one project at most.");
			options.Project = values.Count == 1 ? values[0] : null;
			return options;
		}

		// file:line, or file:line:column as compilers and editors print locations. The line is
		// after the last colon, as Windows paths have one after the drive letter.
		internal static bool TryParseLocation(string text, out string file, out int line)
		{
			file = null;
			line = 0;

			var colon = text.LastIndexOf(':');
			if (colon <= 0 || !TryParseNumber(text.Substring(colon + 1), out line))
				return false;
			file = text.Substring(0, colon);

			var before = file.LastIndexOf(':');
			if (before > 0 && TryParseNumber(file.Substring(before + 1), out var lineBeforeColumn))
			{
				line = lineBeforeColumn;
				file = file.Substring(0, before);
			}

			return file.Length > 0 && line >= 1;
		}

		static bool TryParseNumber(string text, out int number) =>
			int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out number);
	}

	static class ProjectLocator
	{
		// A path names a .unoproj or the directory holding one. Without one, the project is
		// the one in the current directory, or the closest parent that has one, so the
		// preview can be started from anywhere inside the project. Returns an absolute path,
		// which the host needs to make file paths relative to the project.
		public static string Find(string path, string currentDirectory, out string error)
		{
			var project = FindAsGiven(path, currentDirectory, out error);
			return project == null ? null : Canonical(project, OperatingSystem.IsWindows());
		}

		// The path is built into the preview app, so one project has to have one spelling, or
		// the app is rebuilt whenever it changes. On Windows the drive letter keeps the case it
		// was typed with, and VS Code's terminal starts in 'c:\' where others use 'C:\'.
		internal static string Canonical(string path, bool isWindows)
		{
			if (isWindows && path.Length >= 2 && path[1] == ':' && char.IsLetter(path[0]))
				return char.ToUpperInvariant(path[0]) + path.Substring(1);
			return path;
		}

		static string FindAsGiven(string path, string currentDirectory, out string error)
		{
			error = null;

			if (path != null)
			{
				path = Path.GetFullPath(path, currentDirectory);

				if (File.Exists(path))
					return path;

				if (!Directory.Exists(path))
				{
					error = "'" + path + "' does not exist.";
					return null;
				}

				return SingleProjectIn(path, null, out error);
			}

			for (var dir = new DirectoryInfo(currentDirectory); dir != null; dir = dir.Parent)
			{
				if (dir.GetFiles("*.unoproj").Length > 0)
					return SingleProjectIn(dir.FullName, currentDirectory, out error);
			}

			error = "No .unoproj found in '" + currentDirectory + "' or its parents.";
			return null;
		}

		static string SingleProjectIn(string dir, string searchedFrom, out string error)
		{
			error = null;
			var projects = Directory.GetFiles(dir, "*.unoproj");
			if (projects.Length == 1)
				return projects[0];

			error = projects.Length == 0
				? "No .unoproj found in '" + dir + "'."
				: "More than one .unoproj in '" + dir + "', pass the one to preview:"
					+ string.Concat(projects.Select(p => Environment.NewLine + "  " + Path.GetFileName(p)));

			if (searchedFrom != null)
				error += Environment.NewLine + "(found while looking for a project from '" + searchedFrom + "')";

			return null;
		}
	}
}
