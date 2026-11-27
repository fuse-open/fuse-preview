using System.Linq;
using Xunit;
using AndroidLaunch = Fuse.Preview.Launch.Android;
using HostOs = Fuse.Preview.Launch.Android.HostOs;

namespace FusePreview.Tests
{
	public class AndroidToolsTests : IDisposable
	{
		readonly string _dir = TempDir.Create();
		string Sdk => Directory.CreateDirectory(Path.Combine(_dir, "sdk")).FullName;
		string Jdk => Directory.CreateDirectory(Path.Combine(_dir, "jdk")).FullName;

		public void Dispose() => Directory.Delete(_dir, true);

		static Func<string, string> Env(params (string Key, string Value)[] env) =>
			key => env.FirstOrDefault(e => e.Key == key).Value;

		static Func<string> Fails => () => throw new InvalidOperationException("not asked");

		[Fact]
		public void TheConfiguredSdkAndJdkWin()
		{
			var vars = AndroidLaunch.ToolchainVariables(Sdk, Jdk, Env(("JAVA_HOME", "/elsewhere")), Fails, Fails);
			Assert.Equal(Sdk, vars["ANDROID_SDK"]);
			Assert.Equal(Sdk, vars["ANDROID_HOME"]);
			Assert.Equal(Jdk, vars["JAVA_HOME"]);
		}

		[Fact]
		public void UnoFindsWhatIsNotConfigured()
		{
			var vars = AndroidLaunch.ToolchainVariables(null, "", Env(), () => Sdk, () => Jdk);
			Assert.Equal(Sdk, vars["ANDROID_SDK"]);
			Assert.Equal(Jdk, vars["JAVA_HOME"]);
		}

		[Fact]
		public void ASetJavaHomeIsKept()
		{
			var vars = AndroidLaunch.ToolchainVariables(null, null, Env(("JAVA_HOME", Jdk)), () => null, Fails);
			Assert.Equal(Jdk, vars["JAVA_HOME"]);
		}

		[Fact]
		public void AnOldJavaHomeGivesWayToAFoundJdk()
		{
			var old = Directory.CreateDirectory(Path.Combine(_dir, "jdk11")).FullName;
			var reported = new List<string>();
			var vars = AndroidLaunch.ToolchainVariables(
				null, null, Env(("JAVA_HOME", old)), () => null, () => Jdk, dir => dir == old ? 11 : 17, reported.Add);
			Assert.Equal(Jdk, vars["JAVA_HOME"]);
			Assert.Contains("Java 11", Assert.Single(reported));
		}

		[Fact]
		public void AnOldJavaHomeIsKeptWhenNoJdkIsFound()
		{
			var old = Directory.CreateDirectory(Path.Combine(_dir, "jdk11")).FullName;
			var vars = AndroidLaunch.ToolchainVariables(
				null, null, Env(("JAVA_HOME", old)), () => null, () => null, _ => 11);
			Assert.Equal(old, vars["JAVA_HOME"]);
		}

		[Fact]
		public void AJavaHomeOfUnknownVersionIsKept()
		{
			var vars = AndroidLaunch.ToolchainVariables(
				null, null, Env(("JAVA_HOME", Jdk)), () => null, Fails, _ => 0);
			Assert.Equal(Jdk, vars["JAVA_HOME"]);
		}

		[Fact]
		public void TheConfiguredJdkIsNotVersionChecked()
		{
			var vars = AndroidLaunch.ToolchainVariables(
				null, Jdk, Env(("JAVA_HOME", "/elsewhere")), () => null, Fails, _ => 11);
			Assert.Equal(Jdk, vars["JAVA_HOME"]);
		}

		[Fact]
		public void NothingIsSetForWhatIsNotFound()
		{
			var missing = Path.Combine(_dir, "missing");
			var vars = AndroidLaunch.ToolchainVariables(missing, null, Env(("JAVA_HOME", "")), () => null, () => null);
			Assert.Empty(vars);
		}

		[Fact]
		public void AnAndroidHomeTheUserSetIsKept()
		{
			var vars = AndroidLaunch.ToolchainVariables(Sdk, null, Env(("ANDROID_HOME", "/theirs")), () => null, () => null);
			Assert.Equal(Sdk, vars["ANDROID_SDK"]);
			Assert.False(vars.ContainsKey("ANDROID_HOME"));
		}

		[Fact]
		public void WindowsExecutablesHaveTheirExtension()
		{
			Assert.Equal("adb.exe", AndroidLaunch.Exe("adb", HostOs.Windows));
			Assert.Equal("adb", AndroidLaunch.Exe("adb", HostOs.MacOS));
			Assert.Equal("emulator", AndroidLaunch.Exe("emulator", HostOs.Linux));
		}

		[Fact]
		public void AdbComesFromTheSdkFirst()
		{
			var sdkAdb = Path.Combine("sdk", "platform-tools", "adb");
			var exists = new[] { sdkAdb, "/usr/bin/adb" };
			Assert.Equal(sdkAdb, AndroidLaunch.FindAdb("sdk", "", HostOs.Linux, exists.Contains));
		}

		[Fact]
		public void AdbIsFoundOnWindowsWithItsExtension()
		{
			var sdkAdb = Path.Combine("sdk", "platform-tools", "adb.exe");
			Assert.Equal(sdkAdb, AndroidLaunch.FindAdb("sdk", "", HostOs.Windows, new[] { sdkAdb }.Contains));
		}

		[Fact]
		public void AdbFallsBackToTheSystemsThenPath()
		{
			var onPath = Path.Combine("tools", "adb");
			var path = string.Join(Path.PathSeparator, "", "bin", "\"tools\"");

			Assert.Equal("/usr/bin/adb", AndroidLaunch.FindAdb(null, path, HostOs.Linux, new[] { "/usr/bin/adb", onPath }.Contains));
			Assert.Equal(onPath, AndroidLaunch.FindAdb("sdk", path, HostOs.MacOS, new[] { onPath }.Contains));
			var onWindowsPath = Path.Combine("tools", "adb.exe");
			Assert.Equal(onWindowsPath, AndroidLaunch.FindAdb(null, path, HostOs.Windows, new[] { "/usr/bin/adb", onWindowsPath }.Contains));
		}

		[Fact]
		public void NoAdbIsNull()
		{
			Assert.Null(AndroidLaunch.FindAdb("sdk", "bin", HostOs.Windows, _ => false));
			Assert.Null(AndroidLaunch.FindAdb(null, null, HostOs.Linux, _ => false));
		}

		[Fact]
		public void DevicesKeepTheirState()
		{
			var output = "List of devices attached\r\n"
				+ "R58M123\tdevice\r\n"
				+ "emulator-5554\toffline\r\n"
				+ "0123456789ABCDEF\tno permissions (missing udev rules? user is in the plugdev group); see [http://developer.android.com/tools/device.html]\r\n"
				+ "\r\n";

			var devices = AndroidLaunch.ParseDevices(output);
			Assert.Equal(new[] { "R58M123", "emulator-5554", "0123456789ABCDEF" }, devices.Select(d => d.Serial));
			Assert.Equal("device", devices[0].State);
			Assert.StartsWith("no permissions (missing udev rules?", devices[2].State);
		}

		[Fact]
		public void ToolErrorsAreNotDevices()
		{
			Assert.Empty(AndroidLaunch.ParseDevices("No such file or directory"));
		}

		[Fact]
		public void UnusableDevicesAreExplained()
		{
			var hints = AndroidLaunch.UnusableDeviceHints(new[]
			{
				("A", "device"),
				("B", "unauthorized"),
				("C", "no permissions (missing udev rules?)"),
				("????????????", "no permissions"),
				("D", "offline"),
				("E", "bootloader"),
			}, HostOs.Linux);

			Assert.Equal(5, hints.Count);
			Assert.Contains("Allow USB debugging", hints[0]);
			Assert.Contains("plugdev", hints[1]);
			Assert.Contains("plugdev", hints[2]);
			Assert.Contains("adb reconnect", hints[3]);
			Assert.Equal("E: bootloader", hints[4]);
		}

		[Fact]
		public void NoDevicesGetAHintForTheHost()
		{
			var none = new (string, string)[0];
			Assert.Contains("USB driver", Assert.Single(AndroidLaunch.UnusableDeviceHints(none, HostOs.Windows)));
			Assert.Contains("charge-only", Assert.Single(AndroidLaunch.UnusableDeviceHints(none, HostOs.Linux)));
			Assert.Empty(AndroidLaunch.UnusableDeviceHints(none, HostOs.MacOS));
		}

		[Fact]
		public void AccelerationHintsDependOnTheHost()
		{
			Assert.Empty(AndroidLaunch.AccelerationHints(HostOs.MacOS, Env()));
			Assert.Contains(AndroidLaunch.AccelerationHints(HostOs.Windows, Env()), l => l.Contains("Windows Hypervisor Platform"));

			var linux = AndroidLaunch.AccelerationHints(HostOs.Linux, Env(("DISPLAY", ":0")));
			Assert.Contains(linux, l => l.Contains("usermod -aG kvm"));
			Assert.DoesNotContain(linux, l => l.Contains("-no-window"));
			Assert.Contains(AndroidLaunch.AccelerationHints(HostOs.Linux, Env()), l => l.Contains("-no-window"));
		}
	}
}
