using System;
using System.Runtime;
using System.Threading;

namespace Fuse.Preview
{
	static class IdleMemory
	{
		internal static TimeSpan Quiet = TimeSpan.FromSeconds(3);
		static readonly Timer Timer = new Timer(_ => Release(), null, Timeout.Infinite, Timeout.Infinite);
		static int _releases;

		internal static int Releases => _releases;

		public static void ReleaseSoon() => Timer.Change(Quiet, Timeout.InfiniteTimeSpan);

		internal static void Release()
		{
			GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
			GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
			Interlocked.Increment(ref _releases);
		}
	}
}
