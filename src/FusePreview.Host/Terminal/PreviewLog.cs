using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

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

		// Each message printed, and whether it is an error: what the dashboard marks on its
		// charts. Called while printing is locked, so handlers must not print.
		public static event Action<string, bool> Printed;

		public static void Info(string message)
		{
			lock (Lock)
			{
				ClearLiveLine();
				Console.WriteLine(message);
				Keep(message);
				Printed?.Invoke(WithoutLinks(message ?? ""), false);
			}
		}

		public static void Error(string message)
		{
			lock (Lock)
			{
				ClearLiveLine();
				Console.Error.WriteLine(message);
				Keep(message);
				Printed?.Invoke(WithoutLinks(message ?? ""), true);
			}
		}

		// The last lines printed, for the dashboard's log, numbered
		// from 1 in the order they were printed.
		const int KeptLines = 2000;
		static readonly Queue<string> _kept = new Queue<string>();
		static long _printed;

		static void Keep(string message)
		{
			foreach (var line in WithoutLinks(message ?? "").Replace("\r\n", "\n").Split('\n'))
			{
				_kept.Enqueue(line);
				_printed++;
				if (_kept.Count > KeptLines)
					_kept.Dequeue();
			}
		}

		// The kept lines numbered first and after, and the number of the next line to be printed.
		public static (IReadOnlyList<string> Lines, long Next) Since(long first)
		{
			lock (Lock)
			{
				var firstKept = _printed - _kept.Count + 1;
				var skip = Math.Max(0, first - firstKept);
				return (_kept.Skip((int)Math.Min(skip, _kept.Count)).ToList(), _printed + 1);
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

		// url as a link the terminal opens on a click (OSC 8), showing text (the url itself by
		// default). Terminals that do not know these links ignore them; the log keeps the text.
		public static string Link(string url, string text = null)
		{
			text = text ?? url;
			return LinksWork ? "\u001b]8;;" + url + "\u001b\\" + text + "\u001b]8;;\u001b\\" : text;
		}

		// The old Windows console may print the codes, so there only in Windows Terminal.
		static bool LinksWork =>
			IsTerminal && Environment.GetEnvironmentVariable("TERM") != "dumb"
			&& (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("WT_SESSION") != null);

		static readonly Regex LinkCodes = new Regex(@"\u001b\]8;[^;\u001b]*;[^\u001b]*\u001b\\", RegexOptions.Compiled);

		internal static string WithoutLinks(string text) => text.IndexOf('\u001b') < 0 ? text : LinkCodes.Replace(text, "");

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
