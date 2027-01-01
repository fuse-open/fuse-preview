using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32.SafeHandles;

namespace Fuse.Preview.Launch
{
	// One owner per host. Install callbacks run on background threads and can race shutdown.
	public sealed class Desktop : IDisposable
	{
		readonly object _lock = new object();
		Process _running;
		SafeFileHandle _job;
		DirectoryInfo _temp;
		volatile bool _disposed;

		public void Launch(string artifact, bool headless)
		{
			lock (_lock)
			{
				if (_disposed)
					return;

				if (!File.Exists(artifact))
					throw new FileNotFoundException("No desktop preview app to launch.", artifact);

				Stop();
				// The preview ended while the old app was exiting.
				if (_disposed)
					return;

				var app = Install(artifact);
				var info = StartInfo(app, headless);
				PreviewLog.Info("Launching desktop preview" + (headless ? " (headless)" : "") + ": " + Path.GetFileName(app));

				// The job also covers an abrupt exit, when Dispose cannot run (e.g. a terminal
				// or editor killing the CLI). Without this a hidden app could run indefinitely.
				try
				{
					_job = WindowsJob.Create();
					// Decoders may write fixed names in TEMP. Keep each app's scratch
					// files under its own build folder, separate from persistent fs_data.
					_temp = Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(artifact),
						"session-" + Guid.NewGuid().ToString("N")));
					info.Environment["TEMP"] = info.Environment["TMP"] = _temp.FullName;
					var process = new Process { StartInfo = info };
					process.OutputDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) PreviewLog.Info(e.Data); };
					process.ErrorDataReceived += (_, e) => { if (!string.IsNullOrEmpty(e.Data)) PreviewLog.Error(e.Data); };
					_running = process;
					process.Start();
					WindowsJob.Add(_job, process.SafeHandle);
					process.StandardInput.Close();
					process.BeginOutputReadLine();
					process.BeginErrorReadLine();
					PreviewLog.Debug("Desktop preview process " + process.Id);
				}
				catch
				{
					Stop();
					throw;
				}
			}
		}

		// Uno emits the app, native dependencies and runtime config together. Windows locks
		// the loaded DLLs, so run a copy next to obj/ and leave the compiler free to rebuild.
		// Keep fs_data and fs_cache in the same place across successful rebuilds.
		internal static string Install(string artifact)
		{
			var source = new FileInfo(artifact).Directory;
			if (source.Name != "obj" || source.Parent == null)
				throw new ArgumentException("Expected desktop build output in obj/.", nameof(artifact));

			var destination = source.Parent.FullName;
			foreach (var file in source.EnumerateFiles())
				if (!file.Name.StartsWith(".", StringComparison.Ordinal))
					file.CopyTo(Path.Combine(destination, file.Name), overwrite: true);
			return Path.Combine(destination, Path.GetFileName(artifact));
		}

		internal static ProcessStartInfo StartInfo(string app, bool headless)
		{
			// Reuse the dotnet executable that launched the CLI, even if it is not on PATH.
			var host = Environment.ProcessPath;
			var info = new ProcessStartInfo(string.Equals(Path.GetFileNameWithoutExtension(host),
				"dotnet", StringComparison.OrdinalIgnoreCase) ? host : "dotnet")
			{
				WorkingDirectory = Path.GetDirectoryName(app),
				RedirectStandardInput = true,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false,
				CreateNoWindow = true,
			};
			info.ArgumentList.Add(app);
			if (headless)
				info.Environment["UNO_WINDOW_HIDDEN"] = "1";
			return info;
		}

		void Stop()
		{
			_job?.Dispose();
			_job = null;
			try
			{
				WaitForExit(_running);
			}
			finally
			{
				_running = null;
				// Only the private, randomly named directory created for this launch.
				var temp = _temp;
				_temp = null;
				if (temp != null && temp.Exists)
				{
					try { temp.Delete(recursive: true); }
					catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
					{
						PreviewLog.Debug("Could not remove desktop temporary files: " + e.Message);
					}
				}
			}
		}

		void WaitForExit(Process process)
		{
			if (process == null)
				return;
			using (process)
			{
				try
				{
					// Also handle a failure to assign the job after starting the process.
					if (!process.HasExited && !process.WaitForExit(500))
						process.Kill(entireProcessTree: true);
					// It is being ended, which can take long on a busy PC. Its DLLs stay locked
					// until it has exited, so the next app has to wait, unless the preview ends.
					if (!process.WaitForExit(5000) && !_disposed)
					{
						PreviewLog.Info("Waiting for the previous desktop preview to exit");
						while (!_disposed && !process.WaitForExit(500)) { }
					}
				}
				catch (InvalidOperationException) { } // Process.Start failed or it exited during Kill.
			}
		}

		public void Dispose()
		{
			// Before the lock, which Launch holds while it waits for an app to exit.
			_disposed = true;
			lock (_lock)
				Stop();
		}
	}
}
