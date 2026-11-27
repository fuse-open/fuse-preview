using Fuse.Preview;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Uno.ProjectFormat;
using Xunit;

namespace FusePreview.Tests
{
    public class PreviewIconTests : IDisposable
	{
		readonly string _dir = TempDir.Create();

		public void Dispose() => Directory.Delete(_dir, true);

		string Png(string name, int size, Rgba32 color)
		{
			var path = Path.Combine(_dir, name);
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			using (var image = new Image<Rgba32>(size, size, color))
				image.SaveAsPng(path);
			return path;
		}

		Project ProjectWith(string json)
		{
			var path = Path.Combine(_dir, "App.unoproj");
			File.WriteAllText(path, json);
			return Project.Load(path);
		}

		[Fact]
		public void TheLargestIconTheProjectSetsIsUsed()
		{
			Png("small.png", 48, new Rgba32(255, 0, 0));
			Png("Icons/big.png", 512, new Rgba32(0, 0, 255));
			var project = ProjectWith("{ \"Icon\": \"small.png\", \"iOS\": { \"Icons\": { \"iPhone_60_3x\": \"Icons/big.png\" } } }");

			Assert.Equal(Path.Combine(_dir, "Icons", "big.png"), PreviewIcon.FindAppIcon(project, _dir));
		}

		[Fact]
		public void IconPathsWrittenOnWindowsAreFound()
		{
			Png("Assets/Icons/icon.png", 64, new Rgba32(255, 0, 0));
			var project = ProjectWith("{ \"Icon\": \"Assets\\\\Icons\\\\icon.png\" }");

			Assert.Equal(Path.Combine(_dir, "Assets", "Icons", "icon.png"), PreviewIcon.FindAppIcon(project, _dir));
		}

		[Fact]
		public void NoIconMeansTheFallback()
		{
			var fallback = File.ReadAllBytes(Png("fallback.png", 64, new Rgba32(128, 0, 255)));
			var project = ProjectWith("{}");

			Assert.Null(PreviewIcon.FindAppIcon(project, _dir));
			var icon = PreviewIcon.Apply(project, _dir, Path.Combine(_dir, "preamble"), fallback);
			Assert.Equal(fallback, File.ReadAllBytes(icon));
			// In the form uno looks the properties up.
			Assert.Equal("preamble/preview-icon.png", project.GetString("ios.icons.iphone_60_3x"));
			Assert.Equal("preamble/preview-icon.png", project.GetString("ios.icons.ipad_83.5_2x"));
			Assert.Equal("preamble/preview-icon.png", project.GetString("android.icons.xxxhdpi"));
		}

		[Fact]
		public void AVectorIconDoesNotHideTheBadge()
		{
			var fallback = File.ReadAllBytes(Png("fallback.png", 64, new Rgba32(128, 0, 255)));
			var project = ProjectWith("{ \"Android\": { \"Icons\": { \"Vector\": \"icon.xml\" } } }");
			Assert.NotNull(project.GetString("Android.Icons.Vector"));

			PreviewIcon.Apply(project, _dir, Path.Combine(_dir, "preamble"), fallback);
			Assert.Null(project.GetString("Android.Icons.Vector"));
			Assert.True(PreviewIcon.ReplacesBadge("USE_ADAPTIVE_ICON"));
		}

		[Fact]
		public void TheIconIsOnlyRewrittenWhenItChanges()
		{
			var fallback = File.ReadAllBytes(Png("fallback.png", 64, new Rgba32(128, 0, 255)));
			var preamble = Path.Combine(_dir, "preamble");
			var icon = PreviewIcon.Apply(ProjectWith("{}"), _dir, preamble, fallback);
			var old = new DateTime(2020, 1, 1);
			File.SetLastWriteTimeUtc(icon, old);

			PreviewIcon.Apply(ProjectWith("{}"), _dir, preamble, fallback);
			Assert.Equal(old, File.GetLastWriteTimeUtc(icon));

			Png("icon.png", 64, new Rgba32(0, 128, 0));
			PreviewIcon.Apply(ProjectWith("{ \"Icon\": \"icon.png\" }"), _dir, preamble, fallback);
			Assert.True(File.GetLastWriteTimeUtc(icon) > old);
			Assert.NotEqual(fallback, File.ReadAllBytes(icon));
		}

		[Fact]
		public void TheAppIconGetsABadge()
		{
			Png("icon.png", 300, new Rgba32(0, 128, 0));
			var project = ProjectWith("{ \"Icon\": \"icon.png\" }");

			var icon = PreviewIcon.Apply(project, _dir, Path.Combine(_dir, "preamble"), null);

			Assert.Equal(Path.Combine(_dir, "preamble", "preview-icon.png"), icon);
			Assert.Equal("preamble/preview-icon.png", project.GetString("ios.icons.ios_marketing_1024_1x"));
			using (var image = Image.Load<Rgba32>(icon))
			{
				Assert.Equal(1024, image.Width);
				Assert.Equal(new Rgba32(0, 128, 0), image[100, 100]);     // the app icon
				Assert.Equal(new Rgba32(255, 255, 255), image[760, 640]); // the disc, above the triangle
				Assert.True(image[760, 763].R < 60);                      // the triangle
			}
		}
	}
}
