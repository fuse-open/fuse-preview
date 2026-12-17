using System;
using System.Collections.Generic;
using System.IO;
using Fuse.Preview;
using Fuse.Preview.Launch;
using FusePreview.Cli;
using Uno.Build;
using Xunit;

namespace FusePreview.Tests
{
	public class DesktopTests
	{
		static Options Windows(params string[] args) => Options.Parse(args, isMacOS: false, isWindows: true);

		[Fact]
		public void DesktopUsesTheWindowsLoaderAndLoopback()
		{
			var options = Windows("desktop", "My Project");
			Assert.Equal("My Project", options.Project);
			Assert.Equal(new[] { "desktop" }, options.Targets);
			Assert.True(options.Launch);
			Assert.False(options.Headless);
			Assert.False(options.Lan);
			Assert.False(PreviewRunner.NeedsLan(options.Targets));
			Assert.Contains("desktop", PreviewRunner.TargetsOn(isMacOS: false, isWindows: true));
			Assert.Same(PreviewTarget.Desktop, PreviewRunner.TargetFor("desktop"));
			Assert.False(PreviewTarget.Desktop.DefaultStrip);
			Assert.True(PreviewTarget.Android.DefaultStrip);
		}

		[Fact]
		public void HeadlessAffectsOnlyDesktopInAMixedPreview()
		{
			var options = Windows("desktop", "android-emu", "--headless", "--device", "android-emu=emulator-5554");
			Assert.Equal(new[] { "desktop", "android-emu" }, options.Targets);
			Assert.True(options.Headless);
			Assert.Equal("emulator-5554", options.DeviceFor("android-emu"));
			Assert.Null(options.DeviceFor("desktop"));
		}

		[Theory]
		[InlineData("desktop --device 1234", "--device")]
		[InlineData("desktop android --device desktop=1234", "--device")]
		[InlineData("desktop --avd phone", "--avd")]
		[InlineData("desktop --qr", "--qr")]
		[InlineData("desktop android --qr-invert", "--qr")]
		[InlineData("desktop --headless --no-launch", "--headless")]
		[InlineData("desktop --build-only --headless", "--headless")]
		[InlineData("android --headless", "--headless")]
		public void UnsupportedCombinationsExplainTheOption(string arguments, string option)
		{
			var error = Assert.Throws<UsageException>(() => Windows(arguments.Split(' ')));
			Assert.Contains(option, error.Message);
		}

		[Theory]
		[InlineData(true, false)]
		[InlineData(false, false)]
		[InlineData(false, true)]
		public void OtherHostsExplainTheWindowsRequirement(bool mac, bool linuxArm64)
		{
			var error = Assert.Throws<UsageException>(() => Options.Parse(new[] { "desktop" }, mac, linuxArm64));
			Assert.Contains("Windows", error.Message);
			Assert.DoesNotContain("desktop", PreviewRunner.TargetsOn(mac, isWindows: false));
		}

		[Fact]
		public void LoaderOverridesArePreserved()
		{
			var options = new BuildOptions { Strip = true };
			UnoBuild.ConfigureDesktopOptions(PreviewTarget.Android, null, options);
			Assert.DoesNotContain("APPTEST", options.Defines);
			Assert.True(options.Strip);
			UnoBuild.ConfigureDesktopOptions(PreviewTarget.Desktop, null, options);
			UnoBuild.ConfigureDesktopOptions(PreviewTarget.Desktop, null, options);
			Assert.Single(options.Defines, d => d == "APPTEST");
			Assert.False(options.Strip);

			var bin = TempDir.Create();
			try
			{
				var command = Path.Combine(bin, "uno.exe");
				var windows = Directory.CreateDirectory(Path.Combine(bin, "win")).FullName;
				var loader = Path.Combine(windows, "uno-app.dll");
				File.WriteAllText(loader, "stub");
				var settings = new Dictionary<string, string>();
				UnoBuild.ConfigureAppLoaderSettings(command, null, null, settings);
				Assert.Equal(windows, settings["config.appLoader.windows"]);
				Assert.Equal(loader, settings["config.appLoader.assembly"]);
				settings.Clear();
				UnoBuild.ConfigureAppLoaderSettings(command, "custom", "custom/loader.dll", settings);
				Assert.Empty(settings);
				UnoBuild.ConfigureAppLoaderSettings(null, windows, null, settings);
				Assert.Equal(loader, settings["config.appLoader.assembly"]);
				Assert.False(settings.ContainsKey("config.appLoader.windows"));
			}
			finally
			{
				Directory.Delete(bin, true);
			}
		}

		[Fact]
		public void OnlyLaunchTheProductOfThisBuild()
		{
			var dir = TempDir.Create();
			try
			{
				File.WriteAllText(Path.Combine(dir, "Old.exe.dll"), "stale");
				Assert.Null(PreviewRunner.FindArtifact(dir, "desktop"));
				var build = new BuildFile(dir) { Product = "New Name.exe.dll" };
				build.Save(1);
				Assert.Null(PreviewRunner.FindArtifact(dir, "desktop"));
				var app = Path.Combine(dir, build.Product);
				File.WriteAllText(app, "entry");
				Assert.Equal(app, PreviewRunner.FindArtifact(dir, "desktop"));
				build.Product = "Library.dll";
				File.WriteAllText(Path.Combine(dir, build.Product), "library");
				build.Save(2);
				Assert.Null(PreviewRunner.FindArtifact(dir, "desktop"));
			}
			finally
			{
				Directory.Delete(dir, true);
			}
		}

		[Fact]
		public void RebuildDoesNotWriteToTheRunningAppOrItsData()
		{
			var dir = TempDir.Create();
			try
			{
				var obj = Directory.CreateDirectory(Path.Combine(dir, "obj")).FullName;
				var build = Path.Combine(obj, "Test App.exe.dll");
				var data = Path.Combine(Directory.CreateDirectory(Path.Combine(dir, "fs_data")).FullName, "plan");
				File.WriteAllText(data, "saved");
				File.WriteAllText(build, "first");
				File.WriteAllText(Path.Combine(obj, ".lock"), "lock");
				File.WriteAllText(Path.Combine(obj, "Test App.exe.runtimeconfig.json"), "config");
				var app = Desktop.Install(build);
				Assert.True(File.Exists(Path.Combine(dir, "Test App.exe.runtimeconfig.json")));
				Assert.False(File.Exists(Path.Combine(dir, ".lock")));
				var info = Desktop.StartInfo(app, headless: true);
				Assert.Equal(dir, info.WorkingDirectory);
				Assert.Equal(app, Assert.Single(info.ArgumentList));
				Assert.Equal("1", info.Environment["UNO_WINDOW_HIDDEN"]);
				Assert.False(info.UseShellExecute);

				using (File.Open(app, FileMode.Open, FileAccess.Read, FileShare.Read))
					File.WriteAllText(build, "second");
				Assert.Equal("first", File.ReadAllText(app));
				Assert.Equal(app, Desktop.Install(build));
				Assert.Equal("second", File.ReadAllText(app));
				Assert.Equal("saved", File.ReadAllText(data));
			}
			finally
			{
				Directory.Delete(dir, true);
			}
		}
	}
}
