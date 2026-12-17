using System.Linq;
using Fuse.Preview.Launch;
using Xunit;

namespace FusePreview.Tests
{
	// CreateTablet logs to the same console and history that the terminal tests inspect.
	[Collection("Console")]
	public class AndroidAvdsTests : IDisposable
	{
		readonly string _dir = TempDir.Create();
		string Home => Path.Combine(_dir, "avd");
		string Sdk => Path.Combine(_dir, "sdk");

		public void Dispose() => Directory.Delete(_dir, true);

		void Avd(string name, int width, int height, int density, string image = "system-images/android-37/arm64-v8a/")
		{
			var dir = Path.Combine(Home, name + ".avd");
			Directory.CreateDirectory(dir);
			File.WriteAllLines(Path.Combine(Home, name + ".ini"), new[] { "path=" + dir, "target=android-37" });
			File.WriteAllLines(Path.Combine(dir, "config.ini"), new[]
			{
				"AvdId=" + name, "hw.lcd.width=" + width, "hw.lcd.height=" + height, "hw.lcd.density=" + density,
				"image.sysdir.1=" + image, "hw.device.name=phone", "skin.name=phone", "hw.ramSize=2048", "sdcard.size=512M",
			});
		}

		[Fact]
		public void PhonesAndTabletsAreToldApart()
		{
			Avd("Pixel_10", 1080, 2424, 420);
			Avd("Tab", 1600, 2560, 320);
			var avds = AndroidAvds.List(Home);
			Assert.False(avds.Single(a => a.Name == "Pixel_10").IsTablet);
			Assert.True(avds.Single(a => a.Name == "Tab").IsTablet);
		}

		[Fact]
		public void ATabletIsMadeFromAnExistingSystemImage()
		{
			Avd("Pixel_10", 1080, 2424, 420);
			Directory.CreateDirectory(Path.Combine(Sdk, "system-images/android-37/arm64-v8a"));

			Assert.Equal(AndroidAvds.TabletName, AndroidAvds.CreateTablet(Home, Sdk));

			var tablet = AndroidAvds.List(Home).Single(a => a.Name == AndroidAvds.TabletName);
			Assert.True(tablet.IsTablet);
			Assert.Equal("android-37", tablet.Target);
			Assert.Equal("system-images/android-37/arm64-v8a/", tablet.Config["image.sysdir.1"]);
			Assert.Equal("2048", tablet.Config["hw.ramSize"]);
			Assert.Equal("pixel_tablet", tablet.Config["hw.device.name"]);
			Assert.False(tablet.Config.ContainsKey("skin.name"));
			Assert.False(tablet.Config.ContainsKey("sdcard.size"));

			// Asking again reuses it.
			Assert.Equal(AndroidAvds.TabletName, AndroidAvds.CreateTablet(Home, Sdk));
			Assert.Equal(2, AndroidAvds.List(Home).Count);
		}

		[Fact]
		public void NoTabletWithoutASystemImage()
		{
			Avd("Pixel_10", 1080, 2424, 420);
			Assert.Null(AndroidAvds.CreateTablet(Home, Sdk));
		}
		static string AvdHome(params (string Key, string Value)[] env) =>
			AndroidAvds.Home(key => env.FirstOrDefault(e => e.Key == key).Value, Path.Combine("users", "me"));

		[Fact]
		public void TheAvdHomeFollowsTheEmulatorsVariables()
		{
			Assert.Equal(Path.Combine("users", "me", ".android", "avd"), AvdHome());
			Assert.Equal("x", AvdHome(("ANDROID_AVD_HOME", "x"), ("ANDROID_USER_HOME", "u")));
			Assert.Equal(Path.Combine("u", "avd"), AvdHome(("ANDROID_USER_HOME", "u"), ("ANDROID_EMULATOR_HOME", "e")));
			Assert.Equal(Path.Combine("e", "avd"), AvdHome(("ANDROID_EMULATOR_HOME", "e"), ("ANDROID_SDK_HOME", "s")));
			Assert.Equal(Path.Combine("s", ".android", "avd"), AvdHome(("ANDROID_SDK_HOME", "s")));
			Assert.Equal(Path.Combine("users", "me", ".android", "avd"), AvdHome(("ANDROID_AVD_HOME", "")));
		}

		[Fact]
		public void ATabletOutsideAnAvdDirectoryHasNoRelativePath()
		{
			var home = Path.Combine(_dir, "devices");
			var dir = Path.Combine(home, "Pixel_10.avd");
			Directory.CreateDirectory(dir);
			File.WriteAllLines(Path.Combine(home, "Pixel_10.ini"), new[] { "path=" + dir });
			File.WriteAllLines(Path.Combine(dir, "config.ini"), new[] { "image.sysdir.1=system-images/android-37/arm64-v8a/" });
			Directory.CreateDirectory(Path.Combine(Sdk, "system-images/android-37/arm64-v8a"));

			Assert.Equal(AndroidAvds.TabletName, AndroidAvds.CreateTablet(home, Sdk));
			Assert.DoesNotContain(File.ReadAllLines(Path.Combine(home, AndroidAvds.TabletName + ".ini")), l => l.StartsWith("path.rel="));

			Avd("Pixel_10", 1080, 2424, 420);
			AndroidAvds.CreateTablet(Home, Sdk);
			Assert.Contains("path.rel=avd/" + AndroidAvds.TabletName + ".avd", File.ReadAllLines(Path.Combine(Home, AndroidAvds.TabletName + ".ini")));
		}
	}
}
