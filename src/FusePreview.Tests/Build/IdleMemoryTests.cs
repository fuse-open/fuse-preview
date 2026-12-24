using System;
using System.Threading;
using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
	// Other tests build and close sessions, and each of them puts the release off.
	[Collection("Alone")]
	public class IdleMemoryTests
	{
		[Fact]
		public void ReleasesOnceAfterTheLastRequestWhenQuiet()
		{
			IdleMemory.Quiet = TimeSpan.FromMilliseconds(200);
			try
			{
				var before = IdleMemory.Releases;
				IdleMemory.ReleaseSoon();
				Thread.Sleep(50);
				IdleMemory.ReleaseSoon();
				Thread.Sleep(50);
				IdleMemory.ReleaseSoon();
				Assert.Equal(before, IdleMemory.Releases);

				Assert.True(SpinWait.SpinUntil(() => IdleMemory.Releases > before, TimeSpan.FromSeconds(10)));
				Thread.Sleep(400);
				Assert.Equal(before + 1, IdleMemory.Releases);
			}
			finally
			{
				IdleMemory.Quiet = TimeSpan.FromSeconds(3);
			}
		}
	}
}
