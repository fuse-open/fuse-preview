using System;
using System.IO;
using FusePreview.Cli;
using Xunit;

namespace FusePreview.Tests
{
	public class OptionsTests
	{
		static Options Parse(params string[] args) => Options.Parse(args);

		static string ParseError(params string[] args) =>
			Assert.Throws<UsageException>(() => Options.Parse(args)).Message;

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
