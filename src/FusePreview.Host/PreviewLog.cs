using System;
using System.IO;
using System.Text;

namespace Fuse.Preview
{
	// What the preview prints. Debug lines and stack traces only show with -v, or with
	// FUSE_PREVIEW_DEBUG=1 / FUSE_PREVIEW_TRACE=1 when the host runs without the CLI.
	public static class PreviewLog
	{
		static readonly object Lock = new object();

		// uno has left the last line unfinished: a build step whose timer it keeps redrawing.
		static bool _midLine;

		public static bool Verbose { get; set; } =
			Environment.GetEnvironmentVariable("FUSE_PREVIEW_DEBUG") == "1";

		public static bool Trace =>
			Verbose || Environment.GetEnvironmentVariable("FUSE_PREVIEW_TRACE") == "1";

		public static void Info(string message)
		{
			lock (Lock)
			{
				ClearLiveLine();
				Console.WriteLine(message);
			}
		}

		public static void Error(string message)
		{
			lock (Lock)
			{
				ClearLiveLine();
				Console.Error.WriteLine(message);
			}
		}

		public static void Debug(string message)
		{
			if (Verbose)
				Error(message);
		}

		// In a terminal, uno shows each build step on a line that counts the step's seconds
		// until it is done, as 'uno build' does. Elsewhere its output is printed a line at a time.
		public static bool IsTerminal => !Console.IsOutputRedirected;

		// Where uno writes in a terminal. A message printed meanwhile, e.g. what an app logs
		// during a rebuild, clears uno's unfinished line first, and uno redraws it below.
		public static TextWriter LiveWriter() => new LiveConsoleWriter();

		static void ClearLiveLine()
		{
			if (!_midLine)
				return;

			Console.Out.Write("\r" + new string(' ', Math.Max(0, ConsoleWidth() - 1)) + "\r");
			_midLine = false;
		}

		static int ConsoleWidth()
		{
			try
			{
				return Console.BufferWidth > 0 ? Console.BufferWidth : 80;
			}
			catch (IOException)
			{
				return 80;
			}
		}

		sealed class LiveConsoleWriter : TextWriter
		{
			public override Encoding Encoding => Console.OutputEncoding;

			public override void Write(char value)
			{
				lock (Lock)
				{
					Console.Out.Write(value);
					_midLine = value != '\n';
				}
			}

			public override void Write(string value)
			{
				if (string.IsNullOrEmpty(value))
					return;

				lock (Lock)
				{
					Console.Out.Write(value);
					_midLine = !value.EndsWith("\n");
				}
			}

			public override void Flush()
			{
				lock (Lock)
					Console.Out.Flush();
			}
		}
	}
}
