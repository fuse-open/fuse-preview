using System.Linq;
using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
	public class LibraryHooksTests
	{
		// Which hooks there are depends on the libraries this machine's uno config names.
		[Fact]
		public void OnlyKnownHooksAreFound()
		{
			var found = LibraryHooks.Find(TempDir.Create());
			Assert.All(found, h => Assert.Contains(h, LibraryHooks.All));
		}

		[Fact]
		public void EachHookHasItsOwnDefine()
		{
			Assert.Equal(LibraryHooks.All.Length, LibraryHooks.All.Select(h => h.Define).Distinct().Count());
		}
	}
}
