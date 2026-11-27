using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using Uno.ProjectFormat;
using SourceValue = Uno.SourceValue;

namespace Fuse.Preview
{
	// The preview app's icon: the app's own icon with a play badge, so the preview is easy to
	// tell from the app itself, or Fuse's preview icon when the app has none. Every icon
	// property is pointed at one image, which uno scales to each size.
	public static class PreviewIcon
	{
		const int Size = 1024;

		// The icon properties uno reads, in the form it looks them up: Project stores keys in
		// lowerCamelCase per dot-separated part, which leaves "iPhone_60_3x" as it is while
		// uno looks for "iphone_60_3x".
		public static readonly string[] AndroidIcons =
		{
			"android.icons.ldpi", "android.icons.mdpi", "android.icons.hdpi",
			"android.icons.xhdpi", "android.icons.xxhdpi", "android.icons.xxxhdpi",
		};

		public static readonly string[] IosIcons =
		{
			"ios.icons.iphone_20_2x", "ios.icons.iphone_20_3x",
			"ios.icons.iphone_29_2x", "ios.icons.iphone_29_3x",
			"ios.icons.iphone_40_2x", "ios.icons.iphone_40_3x",
			"ios.icons.iphone_60_2x", "ios.icons.iphone_60_3x",
			"ios.icons.ipad_20_1x", "ios.icons.ipad_20_2x",
			"ios.icons.ipad_29_1x", "ios.icons.ipad_29_2x",
			"ios.icons.ipad_40_1x", "ios.icons.ipad_40_2x",
			"ios.icons.ipad_76_1x", "ios.icons.ipad_76_2x",
			"ios.icons.ipad_83.5_2x", "ios.icons.ios_marketing_1024_1x",
		};

		// Points every icon property at outputDir/preview-icon.png: the largest icon the project
		// sets with a play badge, or fallbackPng (which has the badge already) if it sets none.
		// Returns that file, or null with neither.
		public static string Apply(Project project, string projectDir, string outputDir, byte[] fallbackPng)
		{
			byte[] png = null;
			var source = FindAppIcon(project, projectDir);
			if (source != null)
			{
				try
				{
					png = WithBadge(source);
				}
				catch (Exception e)
				{
					PreviewLog.Info("Could not add the preview badge to the app icon " + source + ": " + e.Message);
				}
			}

			png = png ?? fallbackPng;
			if (png == null)
				return null;

			// uno scales an icon again only when it is newer than what it made last time, so the
			// file is rewritten exactly when the icon changes, e.g. when the app gets one.
			var icon = Path.Combine(outputDir, "preview-icon.png");
			if (!File.Exists(icon) || !File.ReadAllBytes(icon).AsSpan().SequenceEqual(png))
			{
				Directory.CreateDirectory(outputDir);
				File.WriteAllBytes(icon, png);
			}

			var relative = Path.GetRelativePath(projectDir, icon).Replace('\\', '/');
			foreach (var property in AndroidIcons.Concat(IosIcons))
				project.MutableProperties[property] = new SourceValue(project.Source, relative);

			// With a vector icon, Android uses it instead of the PNGs above.
			project.MutableProperties.Remove("android.icons.vector");

			return icon;
		}

		// Defines that make Android use the app's adaptive icon XML instead of the PNGs.
		public static bool ReplacesBadge(string define) =>
			define == "USE_ADAPTIVE_ICON" || define == "USE_ROUND_ADAPTIVE_ICON";

		// The largest icon the project sets: "Icon" or any of the per-size icons.
		public static string FindAppIcon(Project project, string projectDir)
		{
			var candidates = new List<string>();
			foreach (var property in new[] { "icon" }.Concat(AndroidIcons).Concat(IosIcons).Concat(SpelledAsInUnoproj()))
			{
				var value = project.GetString(property);
				if (string.IsNullOrWhiteSpace(value))
					continue;

				// A project written on Windows may separate folders with '\', which uno accepts
				// everywhere; on Linux and macOS it would be part of a file name.
				var path = Path.GetFullPath(value.Replace('\\', '/'), projectDir);
				if (File.Exists(path) && !candidates.Contains(path))
					candidates.Add(path);
			}

			string best = null;
			var bestSize = 0;
			foreach (var path in candidates)
			{
				try
				{
					var info = Image.Identify(path);
					if (info != null && info.Width * info.Height > bestSize)
					{
						best = path;
						bestSize = info.Width * info.Height;
					}
				}
				catch (Exception e)
				{
					PreviewLog.Debug("Not an image: " + path + ": " + e.Message);
				}
			}

			return best;
		}

		// How a .unoproj spells the iOS icons ("iPhone_60_3x"), which is stored as written.
		static IEnumerable<string> SpelledAsInUnoproj() =>
			IosIcons.Select(p => p
				.Replace("ios.icons.iphone", "ios.icons.iPhone")
				.Replace("ios.icons.ipad", "ios.icons.iPad")
				.Replace("ios.icons.ios_marketing", "ios.icons.iOS_Marketing"));

		// Draws a white disc with a play triangle in the bottom right corner, like Fuse's
		// preview icon, over the app icon scaled to Size.
		public static byte[] WithBadge(string source)
		{
			using (var image = Image.Load<Rgba32>(source))
			using (var png = new MemoryStream())
			{
				image.Mutate(x => x.Resize(Size, Size));
				DrawBadge(image);
				// A palette source's color type would carry over, quantizing the result again.
				image.SaveAsPng(png, new PngEncoder { ColorType = PngColorType.RgbWithAlpha });
				return png.ToArray();
			}
		}

		static void DrawBadge(Image<Rgba32> image)
		{
			var w = image.Width;
			var radius = w * 0.21;
			var cx = w - radius - w * 0.045;
			var cy = cx;

			// The triangle points right, centred in the disc (a little to the right, as its
			// visual centre is left of its middle).
			var t = radius * 0.5;
			var ax = cx - t * 0.62; var ay = cy - t;
			var bx = ax; var by = cy + t;
			var px = cx + t * 0.95; var py = cy;

			const int samples = 4;
			var outline = radius * 1.06;
			var x0 = (int)Math.Floor(cx - outline);
			var y0 = (int)Math.Floor(cy - outline);
			var x1 = Math.Min(w - 1, (int)Math.Ceiling(cx + outline));
			var y1 = Math.Min(image.Height - 1, (int)Math.Ceiling(cy + outline));

			for (var y = Math.Max(0, y0); y <= y1; y++)
			for (var x = Math.Max(0, x0); x <= x1; x++)
			{
				int inShadow = 0, inDisc = 0, inTriangle = 0;
				for (var sy = 0; sy < samples; sy++)
				for (var sx = 0; sx < samples; sx++)
				{
					var fx = x + (sx + 0.5) / samples;
					var fy = y + (sy + 0.5) / samples;
					var d2 = (fx - cx) * (fx - cx) + (fy - cy) * (fy - cy);
					if (d2 <= outline * outline) inShadow++;
					if (d2 <= radius * radius) inDisc++;
					if (InTriangle(fx, fy, ax, ay, bx, by, px, py)) inTriangle++;
				}

				if (inShadow == 0)
					continue;

				const float n = samples * samples;
				var pixel = image[x, y];
				// A faint ring keeps the disc visible on a white icon.
				pixel = Blend(pixel, new Rgba32(0, 0, 0, 255), 0.18f * (inShadow - inDisc) / n);
				pixel = Blend(pixel, new Rgba32(255, 255, 255, 255), inDisc / n);
				pixel = Blend(pixel, new Rgba32(20, 20, 20, 255), inTriangle / n);
				image[x, y] = pixel;
			}
		}

		static bool InTriangle(double x, double y, double ax, double ay, double bx, double by, double cx, double cy)
		{
			var d1 = (x - bx) * (ay - by) - (ax - bx) * (y - by);
			var d2 = (x - cx) * (by - cy) - (bx - cx) * (y - cy);
			var d3 = (x - ax) * (cy - ay) - (cx - ax) * (y - ay);
			var negative = d1 < 0 || d2 < 0 || d3 < 0;
			var positive = d1 > 0 || d2 > 0 || d3 > 0;
			return !(negative && positive);
		}

		static Rgba32 Blend(Rgba32 under, Rgba32 over, float amount)
		{
			if (amount <= 0)
				return under;
			if (amount > 1)
				amount = 1;

			var a = under.A / 255f;
			var outA = amount + a * (1 - amount);
			byte Mix(byte u, byte o) => (byte)Math.Round(outA == 0 ? 0 : (o * amount + u * a * (1 - amount)) / outA);
			return new Rgba32(Mix(under.R, over.R), Mix(under.G, over.G), Mix(under.B, over.B), (byte)Math.Round(outA * 255));
		}
	}
}
