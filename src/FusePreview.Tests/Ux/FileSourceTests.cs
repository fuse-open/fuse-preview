using Outracks.Simulator.CodeGeneration;
using Xunit;

namespace FusePreview.Tests
{
	public class FileSourceTests
	{
		static readonly string App = Path.Combine(Path.GetTempPath(), "apps", "my-app");

		// Fuse looks up require("./b") from App/a.js as App/b in the bundle, where files are
		// named by their path from the project.
		[Theory]
		[InlineData("Main.js", "Main.js")]
		[InlineData("App/a.js", "App/a.js")]
		[InlineData("Assets/A photo #1.png", "Assets/A photo #1.png")]
		[InlineData("../shared/b.js", "../shared/b.js")]
		public void FilesAreNamedByTheirPathFromTheProject(string file, string descriptor)
		{
			var path = Path.GetFullPath(Path.Combine(App, file));
			Assert.Equal(descriptor, ImportExpression.Descriptor(path, App));
		}
	}
}
