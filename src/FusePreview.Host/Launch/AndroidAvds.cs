using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Fuse.Preview.Launch
{
	// The Android virtual devices on this machine, read from their config files, so a tablet
	// can be found without Android's command line tools. An AVD is <name>.ini, pointing at
	// <name>.avd/config.ini, in the AVD home.
	public static class AndroidAvds
	{
		public const string TabletName = "Fuse_Preview_Tablet";

		public sealed class Avd
		{
			public string Name;
			public string Target;
			public Dictionary<string, string> Config;

			// Android calls a screen at least 600dp wide on its short side a tablet.
			public bool IsTablet => SmallestWidthDp(Config) >= 600;
		}

		public static string Home()
		{
			return Home(Environment.GetEnvironmentVariable, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
		}

		// Where the emulator looks, in its order. ANDROID_EMULATOR_HOME and ANDROID_SDK_HOME are
		// older, but still the usual way on Windows to move .android out of a profile whose path
		// the emulator cannot handle.
		internal static string Home(Func<string, string> env, string userProfile)
		{
			var avdHome = env("ANDROID_AVD_HOME");
			if (!string.IsNullOrEmpty(avdHome))
				return avdHome;

			foreach (var key in new[] { "ANDROID_USER_HOME", "ANDROID_EMULATOR_HOME" })
			{
				var user = env(key);
				if (!string.IsNullOrEmpty(user))
					return Path.Combine(user, "avd");
			}

			var sdkHome = env("ANDROID_SDK_HOME");
			if (!string.IsNullOrEmpty(sdkHome))
				return Path.Combine(sdkHome, ".android", "avd");

			return Path.Combine(userProfile, ".android", "avd");
		}

		public static List<Avd> List(string home)
		{
			var avds = new List<Avd>();
			if (!Directory.Exists(home))
				return avds;

			foreach (var ini in Directory.GetFiles(home, "*.ini").OrderBy(f => f, StringComparer.Ordinal))
			{
				var pointer = ReadIni(ini);
				pointer.TryGetValue("path", out var dir);
				if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
					dir = Path.ChangeExtension(ini, ".avd");

				var config = Path.Combine(dir, "config.ini");
				if (!File.Exists(config))
					continue;

				avds.Add(new Avd
				{
					Name = Path.GetFileNameWithoutExtension(ini),
					Target = pointer.TryGetValue("target", out var target) ? target : null,
					Config = ReadIni(config),
				});
			}

			return avds;
		}

		public static List<string> TabletNames(string home) =>
			List(home).Where(a => a.IsTablet).Select(a => a.Name).ToList();

		public static double SmallestWidthDp(IReadOnlyDictionary<string, string> config)
		{
			if (!TryGetInt(config, "hw.lcd.width", out var width)
				|| !TryGetInt(config, "hw.lcd.height", out var height)
				|| !TryGetInt(config, "hw.lcd.density", out var density)
				|| density <= 0)
				return 0;

			return Math.Min(width, height) * 160.0 / density;
		}

		// Makes a tablet AVD with the system image of an AVD that exists.
		// Returns its name, or null with the reason logged.
		public static string CreateTablet(string home, string sdk)
		{
			var avds = List(home);
			var existing = avds.FirstOrDefault(a => a.Name == TabletName);
			if (existing != null)
				return existing.Name;

			var source = avds.FirstOrDefault(a =>
				a.Config.TryGetValue("image.sysdir.1", out var image)
				&& !string.IsNullOrEmpty(sdk)
				&& Directory.Exists(Path.Combine(sdk, image)));

			if (source == null)
			{
				PreviewLog.Error("There is no tablet emulator, and no emulator to make one from.");
				PreviewLog.Error("Create a tablet in Android Studio's Device Manager, or pass --avd <name>.");
				return null;
			}

			var config = TabletConfig(source.Config);
			var dir = Path.Combine(home, TabletName + ".avd");
			Directory.CreateDirectory(dir);
			WriteIni(Path.Combine(dir, "config.ini"), config);

			var pointer = new Dictionary<string, string>
			{
				["avd.ini.encoding"] = "UTF-8",
				["path"] = dir,
			};
			// path.rel is relative to the .android directory, which only holds the AVDs when
			// they are in its "avd" subdirectory.
			if (Path.GetFileName(Path.TrimEndingDirectorySeparator(home)) == "avd")
				pointer["path.rel"] = "avd/" + TabletName + ".avd";
			if (source.Target != null)
				pointer["target"] = source.Target;
			WriteIni(Path.Combine(home, TabletName + ".ini"), pointer);

			PreviewLog.Info("Created the tablet emulator \"Fuse Preview Tablet\" (" + TabletName + ") from " + source.Name + "'s system image.");
			PreviewLog.Info("It takes a few GB once used; remove it in Android Studio's Device Manager.");
			return TabletName;
		}

		// The source AVD's settings, with a 10" tablet screen instead of its own, and without
		// what belongs to that device. 1920x1200 at 240 dpi is 800dp on its short side, like a
		// Pixel Tablet, with no more pixels than a phone: recent system images render in
		// software, and a Pixel Tablet's 2560x1600 makes the emulator too slow to use.
		public static Dictionary<string, string> TabletConfig(IReadOnlyDictionary<string, string> source)
		{
			var dropped = new[] { "AvdId", "avd.ini.displayname", "hw.device.", "hw.lcd.", "hw.initialOrientation",
				"showDeviceFrame", "skin.", "sdcard.", "hw.sdCard", "disk.dataPartition.size", "fastboot.", "emulator.dev." };

			var config = source
				.Where(kv => !dropped.Any(d => d.EndsWith(".") ? kv.Key.StartsWith(d, StringComparison.Ordinal) : kv.Key == d))
				.ToDictionary(kv => kv.Key, kv => kv.Value);

			config["AvdId"] = TabletName;
			config["avd.ini.displayname"] = "Fuse Preview Tablet";
			config["hw.device.manufacturer"] = "Google";
			config["hw.device.name"] = "pixel_tablet";
			config["hw.lcd.width"] = "1920";
			config["hw.lcd.height"] = "1200";
			config["hw.lcd.density"] = "240";
			config["hw.initialOrientation"] = "landscape";
			config["showDeviceFrame"] = "no";
			config["hw.sdCard"] = "no";
			config["disk.dataPartition.size"] = "4G";
			config["fastboot.forceColdBoot"] = "no";
			config["fastboot.forceFastBoot"] = "yes";
			return config;
		}

		static bool TryGetInt(IReadOnlyDictionary<string, string> config, string key, out int value)
		{
			value = 0;
			return config.TryGetValue(key, out var text)
				&& int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
		}

		static Dictionary<string, string> ReadIni(string path)
		{
			var values = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (var line in File.ReadAllLines(path))
			{
				var eq = line.IndexOf('=');
				if (eq > 0 && !line.TrimStart().StartsWith("#"))
					values[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
			}
			return values;
		}

		static void WriteIni(string path, IReadOnlyDictionary<string, string> values)
		{
			File.WriteAllLines(path, values
				.OrderBy(kv => kv.Key, StringComparer.Ordinal)
				.Select(kv => kv.Key + "=" + kv.Value));
		}
	}
}
