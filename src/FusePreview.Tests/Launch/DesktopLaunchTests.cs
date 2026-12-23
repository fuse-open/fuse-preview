using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Fuse.Preview;
using Fuse.Preview.Launch;
using Xunit;

namespace FusePreview.Tests
{
	// Launches real processes, which run FakeApp in place of a preview app.
	[Collection("Console")]
	public class DesktopLaunchTests : IDisposable
	{
		sealed class WindowsFact : FactAttribute
		{
			public WindowsFact()
			{
				if (!OperatingSystem.IsWindows())
					Skip = "The desktop preview runs on Windows.";
			}
		}

		const string Waiting = "Waiting for the previous desktop preview to exit";

		readonly string _dir = TempDir.Create();
		readonly Desktop _desktop = new Desktop();
		readonly string _app;
		long _logged = PreviewLog.Since(long.MaxValue).Next;

		public DesktopLaunchTests()
		{
			_app = FakeApp.Build(_dir);
		}

		public void Dispose()
		{
			_desktop.Dispose();
			Directory.Delete(_dir, true);
		}

		[WindowsFact]
		public async Task TheNextAppStartsOnceASlowOneHasExited()
		{
			_desktop.Launch(_app, headless: true);
			using var first = await StartedApp();
			using var slow = new SlowExit(first.Id);

			var launch = Task.Run(() => _desktop.Launch(_app, headless: true));
			await Until(() => launch.IsCompleted || IsPrinted(Waiting));
			Assert.False(launch.IsCompleted, launch.Exception?.InnerException.Message);

			slow.LetGo();
			await launch;
			Assert.True(IsGone(first));
			using var second = await StartedApp();
			Assert.False(second.HasExited);
		}

		[WindowsFact]
		public async Task ThePreviewCanEndWhileAnAppIsSlowToExit()
		{
			_desktop.Launch(_app, headless: true);
			using var first = await StartedApp();
			using var slow = new SlowExit(first.Id);

			var launch = Task.Run(() => _desktop.Launch(_app, headless: true));
			await Until(() => launch.IsCompleted || IsPrinted(Waiting));
			_desktop.Dispose();
			await launch;
			Assert.False(IsGone(first));
			Assert.False(IsPrinted(FakeApp.Greeting));

			slow.LetGo();
			await Until(() => IsGone(first));
		}

		// The process of the app launched last.
		async Task<Process> StartedApp()
		{
			await Until(() => IsPrinted(FakeApp.Greeting));
			var (lines, next) = PreviewLog.Since(_logged);
			_logged = next;
			return Process.GetProcessById(int.Parse(lines.Last(l => l.StartsWith(FakeApp.Greeting)).Substring(FakeApp.Greeting.Length)));
		}

		// HasExited is already true for a process that is being ended.
		static bool IsGone(Process process) => process.WaitForExit(0);

		bool IsPrinted(string line) => PreviewLog.Since(_logged).Lines.Any(l => l.StartsWith(line));

		static async Task Until(Func<bool> condition)
		{
			for (var i = 0; !condition(); ++i)
			{
				Assert.True(i < 600, "Nothing happened in a minute.");
				await Task.Delay(100);
			}
		}

		// Holds up the exit of a process, as a busy PC can: one that is debugged is not gone
		// before its debugger has seen it exit.
		sealed class SlowExit : IDisposable
		{
			readonly ManualResetEventSlim _letGo = new ManualResetEventSlim();
			readonly TaskCompletionSource _attached = new TaskCompletionSource();
			readonly Thread _debugger;

			public SlowExit(int process)
			{
				_debugger = new Thread(() => Debug(process)) { IsBackground = true };
				_debugger.Start();
				_attached.Task.GetAwaiter().GetResult();
			}

			public void LetGo() => _letGo.Set();

			public void Dispose()
			{
				LetGo();
				_debugger.Join();
			}

			void Debug(int process)
			{
				if (!DebugActiveProcess(process))
				{
					_attached.SetException(new Win32Exception(Marshal.GetLastWin32Error()));
					return;
				}
				_attached.SetResult();

				DebugEvent e;
				do
				{
					WaitForDebugEvent(out e, Timeout.Infinite);
					if (e.Code == ProcessCreated || e.Code == DllLoaded)
						CloseHandle(e.File);
					if (e.Code == ProcessExited)
						_letGo.Wait();
					ContinueDebugEvent(e.Process, e.Thread, ExceptionNotHandled);
				}
				while (e.Code != ProcessExited);
			}

			// DEBUG_EVENT from minwinbase.h; File is the first field of the events that have one.
			[StructLayout(LayoutKind.Sequential, Size = 256)]
			struct DebugEvent
			{
				public int Code, Process, Thread;
				public IntPtr File;
			}

			const int ProcessCreated = 3, ProcessExited = 5, DllLoaded = 6;
			const uint ExceptionNotHandled = 0x80010001;

			[DllImport("kernel32.dll", SetLastError = true)]
			static extern bool DebugActiveProcess(int process);

			[DllImport("kernel32.dll")]
			static extern bool WaitForDebugEvent(out DebugEvent e, int milliseconds);

			[DllImport("kernel32.dll")]
			static extern bool ContinueDebugEvent(int process, int thread, uint status);

			[DllImport("kernel32.dll")]
			static extern bool CloseHandle(IntPtr handle);
		}
	}
}
