using Fuse.Preview;
using Uno.ProjectFormat;
using Xunit;

namespace FusePreview.Tests
{
    public class AppNameTests
	{
		static Project Named(string json)
		{
			var dir = TempDir.Create();
			var path = Path.Combine(dir, "sticky-headers.unoproj");
			File.WriteAllText(path, json);
			var project = Project.Load(path);
			PreviewProject.NamePreviewApp(project);
			return project;
		}

		[Fact]
		public void WithoutTitleTheProjectNameIsUsed()
		{
			var project = Named("{}");
			Assert.Equal("sticky-headers (preview)", project.GetString("Title"));
		}

		static string Title(string json)
		{
			var path = Path.Combine(TempDir.Create(), "sticky-headers.unoproj");
			File.WriteAllText(path, json);
			return PreviewProject.Title(path);
		}

		[Fact]
		public void TheDashboardShowsTheTitleOrTheProjectName()
		{
			Assert.Equal("Sticky Headers", Title("{ \"Title\": \" Sticky Headers \" }"));
			Assert.Equal("sticky-headers", Title("{}"));
			Assert.Equal("sticky-headers", Title("not json"));
		}

		[Fact]
		public void TitleIsUsed()
		{
			var project = Named("{ \"Title\": \"Sticky Headers\" }");
			Assert.Equal("Sticky Headers (preview)", project.GetString("Title"));
		}

		[Fact]
		public void LabelsThatUseTheTitleAreMarkedOnce()
		{
			var project = Named("{ \"Title\": \"Sticky\", \"Android\": { \"ApplicationLabel\": \"$(Title) Pro\" } }");
			Assert.Equal("Sticky Pro (preview)", project.GetString("Android.ApplicationLabel"));
			Assert.Equal("Sticky (preview)", project.GetString("Title"));
		}

		[Fact]
		public void AppLabelsSetByTheProjectAreMarkedToo()
		{
			var project = Named("{ \"Title\": \"Sticky\", \"Android\": { \"ApplicationLabel\": \"Sticky A\" }, \"iOS\": { \"BundleName\": \"Sticky I\" } }");
			Assert.Equal("Sticky A (preview)", project.GetString("Android.ApplicationLabel"));
			Assert.Equal("Sticky I (preview)", project.GetString("iOS.BundleName"));
		}
	}
}
