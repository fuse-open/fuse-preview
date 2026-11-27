using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Fuse.Preview.Launch
{
	// Runs the command line tools that install and start the preview app.
	static class Tool
	{
		// Long enough for adb to start its server, short enough that a tool that hangs (adb
		// asking a device stuck offline) does not block the launch for good.
		public const int QuickTimeout = 60000;

		// Returns stdout and stderr together; a tool that cannot start or does not finish in
		// time answers with the reason, so callers that parse the output must accept text that
		// is not what they asked for. Pass Timeout.Infinite for long operations.
		public static string Capture(string exe, string args, int timeoutMs = QuickTimeout)
		{
			try
			{
				return Execute(exe, args, timeoutMs);
			}
			catch (Exception e)
			{
				return e.Message;
			}
		}

		// Prints the tool's output when echo is set, or with -v. No timeout by default, since
		// installing an app or booting a simulator takes as long as it takes.
		public static void Run(string exe, string args, bool echo = false, int timeoutMs = Timeout.Infinite)
		{
			PreviewLog.Debug("$ " + exe + " " + args);

			try
			{
				var output = Execute(exe, args, timeoutMs).Trim();

				if (echo)
					PreviewLog.Info(output);
				else if (output.Length > 0)
					PreviewLog.Debug(output);
			}
			catch (Exception e)
			{
				PreviewLog.Error("Failed to run " + exe + ": " + e.Message);
			}
		}

		// A child that outlives this call, e.g. an emulator. Its output is forwarded to the log.
		// Ctrl+C still reaches it: it stays in this process group on Unix and in this console
		// on Windows, where the shell would give it a console of its own. Returns null, with
		// the reason logged, when it cannot start.
		public static Process Start(string exe, string args)
		{
			try
			{
				var process = new Process { StartInfo = StartInfo(exe, args) };
				process.OutputDataReceived += (_, e) => { if (e.Data != null) PreviewLog.Info(e.Data); };
				process.ErrorDataReceived += (_, e) => { if (e.Data != null) PreviewLog.Info(e.Data); };
				process.Start();
				process.StandardInput.Close();
				process.BeginOutputReadLine();
				process.BeginErrorReadLine();
				return process;
			}
			catch (Exception e)
			{
				PreviewLog.Error("Failed to start " + exe + ": " + e.Message);
				return null;
			}
		}

		// Both streams are read at once: a child that fills one pipe while the other is
		// being read to its end would otherwise wait forever, and Windows pipes are small.
		static string Execute(string exe, string args, int timeoutMs)
		{
			using (var p = Process.Start(StartInfo(exe, args)))
			{
				// Tools that read stdin, such as adb shell, get end of input instead of waiting.
				p.StandardInput.Close();
				var stdout = p.StandardOutput.ReadToEndAsync();
				var stderr = p.StandardError.ReadToEndAsync();

				if (!p.WaitForExit(timeoutMs))
				{
					Kill(p);
					return exe + " " + args + " did not finish within " + timeoutMs / 1000 + " seconds.";
				}

				// A child the tool left running may hold the pipes open after it exits.
				if (!Task.WaitAll(new Task[] { stdout, stderr }, timeoutMs))
					return exe + " " + args + " did not close its output within " + timeoutMs / 1000 + " seconds.";

				return stdout.Result + stderr.Result;
			}
		}

		static void Kill(Process p)
		{
			try
			{
				p.Kill(entireProcessTree: true);
			}
			catch (Exception)
			{
				// It exited on its own meanwhile.
			}
		}

		// Every stream is redirected: on Unix, .NET puts the terminal back into line mode with
		// echo while a child that shares it is alive, which breaks the single-key commands.
		static ProcessStartInfo StartInfo(string exe, string args)
		{
			return new ProcessStartInfo(exe, args)
			{
				RedirectStandardInput = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false
			};
		}
	}
}
