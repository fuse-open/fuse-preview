using System;
using System.Threading;
using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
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

				Thread.Sleep(600);
				Assert.Equal(before + 1, IdleMemory.Releases);
			}
			finally
			{
				IdleMemory.Quiet = TimeSpan.FromSeconds(3);
			}
		}
	}
}
