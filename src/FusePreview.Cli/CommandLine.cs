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
		public bool Rebuild = true;
		public bool Verbose;

		// --device values by target.
		readonly Dictionary<string, string> _devices = new Dictionary<string, string>();

		public string DeviceFor(string target)
		{
			return _devices.TryGetValue(target, out var device) ? device : null;
		}

		public static Options Parse(string[] args) =>
			Parse(args, OperatingSystem.IsMacOS(), OperatingSystem.IsLinux() && RuntimeInformation.OSArchitecture == Architecture.Arm64);

		// The host is given as parameters so the checks for other systems can be tested on a Mac.
		internal static Options Parse(string[] args, bool isMacOS, bool isLinuxArm64 = false)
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
				throw new UsageException("Unknown preview target '" + (args.Length > 0 ? args[0] : "") + "', expected one of: " + string.Join(", ", PreviewRunner.TargetsOn(isMacOS)) + ".");

			// iOS targets are recognised off macOS too, so the error says what they need rather
			// than calling them unknown.
			if (!isMacOS && options.Targets.Any(PreviewRunner.IsIos))
				throw new UsageException(PreviewRunner.Unsupported(options.Targets, isMacOS, isLinuxArm64));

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
					case "--tablet":
						options.Tablet = true;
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

			if (plainDevice != null)
			{
				if (options.Targets.Count > 1)
					throw new UsageException("With several targets, say which one a device is for: --device <target>=" + plainDevice + ".");
				options._devices[options.Targets[0]] = plainDevice;
			}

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
