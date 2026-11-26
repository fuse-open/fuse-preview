using System;
using System.Diagnostics;

namespace Fuse.Preview.Launch
{
	// Runs the command line tools that install and start the preview app.
	static class Tool
	{
		// Returns stdout and stderr together; a tool that cannot start answers with the reason,
		// so callers that parse the output must accept text that is not what they asked for.
		public static string Capture(string exe, string args)
		{
			try
			{
				using (var p = Process.Start(StartInfo(exe, args)))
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

		// Prints the tool's output when echo is set, or with -v.
		public static void Run(string exe, string args, bool echo = false)
		{
			PreviewLog.Debug("$ " + exe + " " + args);

			try
			{
				using (var p = Process.Start(StartInfo(exe, args)))
				{
					var output = (p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd()).Trim();
					p.WaitForExit();

					if (echo)
						PreviewLog.Info(output);
					else if (output.Length > 0)
						PreviewLog.Debug(output);
				}
			}
			catch (Exception e)
			{
				PreviewLog.Error("Failed to run " + exe + ": " + e.Message);
			}
		}

		// A child that outlives this call, e.g. an emulator; it still stops with the preview.
		public static Process Start(string exe, string args)
		{
			return Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = true });
		}

		static ProcessStartInfo StartInfo(string exe, string args)
		{
			return new ProcessStartInfo(exe, args)
			{
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false
			};
		}
	}
}
