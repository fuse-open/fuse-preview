using System;

namespace Fuse.Preview
{
	// What the preview prints. Debug lines and stack traces only show with -v, or with
	// FUSE_PREVIEW_DEBUG=1 / FUSE_PREVIEW_TRACE=1 when the host runs without the CLI.
	public static class PreviewLog
	{
		static readonly object Lock = new object();

		public static bool Verbose { get; set; } =
			Environment.GetEnvironmentVariable("FUSE_PREVIEW_DEBUG") == "1";

		public static bool Trace =>
			Verbose || Environment.GetEnvironmentVariable("FUSE_PREVIEW_TRACE") == "1";

		public static void Info(string message)
		{
			lock (Lock)
				Console.WriteLine(message);
		}

		public static void Error(string message)
		{
			lock (Lock)
				Console.Error.WriteLine(message);
		}

		public static void Debug(string message)
		{
			if (Verbose)
				Error(message);
		}
	}
}
