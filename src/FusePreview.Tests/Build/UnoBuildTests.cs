using Fuse.Preview;
using Uno.Compiler.API.Domain.IL;
using Uno.Compiler.API.Domain.IL.Types;
using Xunit;

namespace FusePreview.Tests.Build
{
	public class UnoBuildTests
	{
		[Fact]
		public void TheCompilersStaticTypesDoNotKeepABuildsBackendData()
		{
			DataType.Null.Tag = new object();
			DataType.Void.Tag = new object();
			DataType.Invalid.Tag = new object();
			DataType.MethodGroup.Tag = new object();
			Function.Null.Tag = new object();

			UnoBuild.ClearStaticTags();

			Assert.Null(DataType.Null.Tag);
			Assert.Null(DataType.Void.Tag);
			Assert.Null(DataType.Invalid.Tag);
			Assert.Null(DataType.MethodGroup.Tag);
			Assert.Null(Function.Null.Tag);
		}
	}
}
