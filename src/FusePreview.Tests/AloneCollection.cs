using Xunit;

namespace FusePreview.Tests
{
	// For tests that disturb others or are disturbed by them. They run when the others are done.
	[CollectionDefinition("Alone", DisableParallelization = true)]
	public class AloneCollection
	{
	}
}
