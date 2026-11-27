using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
	public class ProjectChangesTests
	{
		[Theory]
		[InlineData("/app/Native/Vibrate.uno")]
		[InlineData("/app/Android/Vibrator.java")]
		[InlineData("/app/iOS/Haptics.mm")]
		[InlineData("/app/iOS/Haptics.h")]
		[InlineData("/app/App.unoproj")]
		public void CodeNeedsARebuild(string path)
		{
			Assert.True(ProjectChanges.IsCode(path));
		}

		[Theory]
		[InlineData("/app/MainView.ux")]
		[InlineData("/app/main.js")]
		[InlineData("/app/Assets/logo.png")]
		public void UxScriptsAndAssetsDoNot(string path)
		{
			Assert.False(ProjectChanges.IsCode(path));
		}
	}
}
