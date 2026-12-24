using Fuse.Preview;
using FusePreview.Cli;
using Xunit;

namespace FusePreview.Tests
{
    public class OptionsTests
	{
		// As on a Mac, where every mobile target can be previewed, whatever runs the tests.
		static Options Parse(params string[] args) => Options.Parse(args, isMacOS: true);

		static string ParseError(params string[] args) =>
			Assert.Throws<UsageException>(() => Options.Parse(args, isMacOS: true)).Message;

		static string ParseErrorOffMac(params string[] args) =>
			Assert.Throws<UsageException>(() => Options.Parse(args, isMacOS: false)).Message;

		[Fact]
		public void OneTarget()
		{
			var o = Parse("ios-sim");
			Assert.Equal(new[] { "ios-sim" }, o.Targets);
			Assert.Null(o.Project);
			Assert.Equal(Options.DefaultPort, o.Port);
			Assert.True(o.Launch);
			Assert.False(o.BuildOnly);
		}

		[Fact]
		public void SeveralTargetsKeepTheirOrderWithoutDuplicates()
		{
			var o = Parse("android-emu", "ios-sim", "android-emu", "app");
			Assert.Equal(new[] { "android-emu", "ios-sim" }, o.Targets);
			Assert.Equal("app", o.Project);
		}

		[Fact]
		public void UnknownTarget()
		{
			Assert.Contains("Unknown preview target 'web'", ParseError("web"));
		}

		[Fact]
		public void PlainDeviceGoesToTheOnlyTarget()
		{
			var o = Parse("android", "--device", "emulator-5554");
			Assert.Equal("emulator-5554", o.DeviceFor("android"));
		}

		[Fact]
		public void PlainDeviceWithSeveralTargetsIsRejected()
		{
			Assert.Contains("say which one", ParseError("android", "ios-sim", "--device", "x"));
		}

		[Fact]
		public void DevicePerTarget()
		{
			var o = Parse("android", "ios", "--device", "android=R5CT", "--device", "ios=0000-AAAA");
			Assert.Equal("R5CT", o.DeviceFor("android"));
			Assert.Equal("0000-AAAA", o.DeviceFor("ios"));
		}

		[Fact]
		public void DeviceForATargetNotPreviewed()
		{
			Assert.Contains("not being previewed", ParseError("android", "--device", "ios=1"));
		}

		[Fact]
		public void DeviceNameWithEqualsSignThatIsNotATarget()
		{
			var o = Parse("ios-sim", "--device", "a=b");
			Assert.Equal("a=b", o.DeviceFor("ios-sim"));
		}

		[Theory]
		[InlineData("abc")]
		[InlineData("0")]
		[InlineData("65535")]
		public void InvalidPort(string port)
		{
			Assert.Contains("--port expects a number", ParseError("android", "--port", port));
		}

		[Fact]
		public void OptionWithoutValue()
		{
			Assert.Equal("--device expects a value.", ParseError("android", "--device", "-v"));
			Assert.Equal("--port expects a value.", ParseError("android", "--port"));
		}

		[Fact]
		public void UnknownOption()
		{
			Assert.Equal("Unknown option '--devcie'.", ParseError("android", "--devcie", "x"));
		}

		[Fact]
		public void TwoProjects()
		{
			Assert.Contains("Only one project", ParseError("android", "a", "b"));
		}

		[Fact]
		public void Defines()
		{
			var o = Parse("ios-sim", "-DENABLE_IMPLICIT_GRAPHICSVIEW", "-D", "MY_FLAG", "-DMY_FLAG");
			Assert.Equal(new[] { "ENABLE_IMPLICIT_GRAPHICSVIEW", "MY_FLAG" }, o.Defines);
		}

		[Theory]
		[InlineData("-D")]
		[InlineData("-D1ABC")]
		[InlineData("-DA-B")]
		public void InvalidDefines(string arg)
		{
			var message = ParseError("ios-sim", arg);
			Assert.True(message.Contains("-D expects") || message == "-D expects a value.", message);
		}

		[Fact]
		public void Lan()
		{
			Assert.False(Parse("android").Lan);
			Assert.True(Parse("android", "--lan").Lan);
		}

		[Fact]
		public void RebuildsUnlessToldNotTo()
		{
			Assert.True(Parse("ios-sim").Rebuild);
			Assert.False(Parse("ios-sim", "--no-rebuild").Rebuild);
		}

		[Fact]
		public void Tablet()
		{
			Assert.True(Parse("ios-sim", "--tablet").Tablet);
			Assert.True(Parse("android", "android-emu", "--tablet").Tablet);
			Assert.Contains("needs ios-sim or android-emu", ParseError("android", "ios", "--tablet"));
		}

		[Fact]
		public void BuildOnlyDoesNotLaunch()
		{
			var o = Parse("android", "--build-only");
			Assert.True(o.BuildOnly);
			Assert.False(o.Launch);
		}

		[Theory]
		[InlineData("ios-sim")]
		[InlineData("ios")]
		[InlineData("android ios")]
		[InlineData("android-emu ios-sim --tablet")]
		public void IosTargetsNeedAMac(string args)
		{
			var message = ParseErrorOffMac(args.Split(' '));
			Assert.Contains("macOS with Xcode", message);
			Assert.Contains("preview with android or android-emu", message);
		}

		[Fact]
		public void BothIosTargetsAreNamed()
		{
			Assert.StartsWith("ios and ios-sim need macOS", ParseErrorOffMac("ios", "ios-sim"));
			Assert.StartsWith("ios-sim needs macOS", ParseErrorOffMac("ios-sim"));
		}

		[Fact]
		public void AndroidTargetsWorkOffMac()
		{
			var o = Options.Parse(new[] { "android", "android-emu", "--tablet", "--lan" }, isMacOS: false);
			Assert.Equal(new[] { "android", "android-emu" }, o.Targets);
			Assert.True(o.Tablet);
		}

		[Fact]
		public void OffMacOnlyAndroidTargetsAreOffered()
		{
			var message = ParseErrorOffMac("web");
			Assert.Contains("expected one of: android, android-emu.", message);
			Assert.Contains("android, android-emu, ios, ios-sim", ParseError("web"));
		}

		[Fact]
		public void OffMacTabletOnlyMentionsTheEmulator()
		{
			Assert.Equal("--tablet picks a tablet emulator, so it needs android-emu.", ParseErrorOffMac("android", "--tablet"));
		}

		[Fact]
		public void AndroidCannotBeBuiltOnLinuxArm64()
		{
			Assert.Contains("Linux on ARM64", PreviewRunner.Unsupported(new[] { "android-emu" }, isMacOS: false, isLinuxArm64: true));
			Assert.Null(PreviewRunner.Unsupported(new[] { "android", "android-emu" }, isMacOS: false, isLinuxArm64: false));
			Assert.Null(PreviewRunner.Unsupported(new[] { "android", "ios-sim" }, isMacOS: true, isLinuxArm64: false));
		}

		[Fact]
		public void IosOnLinuxArm64DoesNotSuggestAndroid()
		{
			var message = Assert.Throws<UsageException>(() => Options.Parse(new[] { "ios-sim" }, isMacOS: false, isLinuxArm64: true)).Message;
			Assert.Contains("macOS with Xcode", message);
			Assert.DoesNotContain("android-emu", message);
		}

		[Fact]
		public void NonAsciiBuildPathsAreOnlyAProblemOnWindows()
		{
			var paths = new[] { @"C:\Users\José\App", @"C:\Android\Sdk", null, "" };
			Assert.Equal(new[] { @"C:\Users\José\App" }, PreviewRunner.NonAsciiBuildPaths(true, paths));
			Assert.Empty(PreviewRunner.NonAsciiBuildPaths(false, paths));
		}

		[Fact]
		public void DriveLetterIsUpperCaseOnWindows()
		{
			Assert.Equal(@"C:\Users\me\App\App.unoproj", ProjectLocator.Canonical(@"c:\Users\me\App\App.unoproj", isWindows: true));
			Assert.Equal(@"\\server\share\App.unoproj", ProjectLocator.Canonical(@"\\server\share\App.unoproj", isWindows: true));
			Assert.Equal("/home/me/c:/App.unoproj", ProjectLocator.Canonical("/home/me/c:/App.unoproj", isWindows: false));
			Assert.Equal("c:/x", ProjectLocator.Canonical("c:/x", isWindows: false));
		}

		[Fact]
		public void ProjectPathsCompareAsTheFileSystemDoes()
		{
			Assert.True(ProxyServer.SameProject(@"c:\App\App.unoproj", @"C:\App\App.unoproj", ignoreCase: true));
			Assert.False(ProxyServer.SameProject("/home/me/App/App.unoproj", "/home/me/app/App.unoproj", ignoreCase: false));
			Assert.True(ProxyServer.SameProject("/home/me/App/App.unoproj", "/home/me/App/App.unoproj", ignoreCase: false));
			Assert.False(ProxyServer.SameProject(null, "/a/App.unoproj", ignoreCase: true));
		}

		[Fact]
		public void FolderNamedLikeATargetIsAmbiguous()
		{
			var dir = TempDir.Create();
			Directory.CreateDirectory(Path.Combine(dir, "ios"));
			var previous = Directory.GetCurrentDirectory();
			try
			{
				Directory.SetCurrentDirectory(dir);
				Assert.Contains("write ./ios", ParseError("ios-sim", "ios"));
				Assert.Equal("./ios", Parse("ios-sim", "./ios").Project);
			}
			finally
			{
				Directory.SetCurrentDirectory(previous);
				Directory.Delete(dir, true);
			}
		}
	}
}
