using System;
using System.Text;
using QRCoder;

namespace Fuse.Preview
{
	// A QR code drawn in the terminal with block characters, two rows of modules to a line.
	// Dark on light, as cameras expect, whatever the terminal's colors: in a terminal the
	// colors are set; elsewhere light modules are '█', which suits the usual dark background.
	// Inverted, it is light on dark, which some scanners cannot read.
	static class QrCode
	{
		const int QuietZone = 2;

		public static string Draw(string text, bool colors, bool invert = false)
		{
			// Whether the foreground draws the code's dark modules (or else its light ones). With
			// colors it always does, in black, or in white when inverted; without, the foreground
			// is the terminal's light text, which draws the light modules unless inverted.
			var drawDark = colors || invert;
			using (var generator = new QRCodeGenerator())
			using (var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M))
			{
				var modules = data.ModuleMatrix;
				var size = modules.Count;
				bool Dark(int x, int y) =>
					x >= QuietZone && y >= QuietZone && x < size - QuietZone && y < size - QuietZone && modules[y][x];

				// QRCoder already adds a quiet zone of 4 modules; 2 are enough and save space.
				var lines = new StringBuilder();
				for (var y = QuietZone; y < size - QuietZone; y += 2)
				{
					if (colors)
						lines.Append(invert ? "\u001b[97;40m" : "\u001b[30;47m");
					for (var x = QuietZone; x < size - QuietZone; ++x)
					{
						var top = Dark(x, y) == drawDark;
						var bottom = (y + 1 < size - QuietZone && Dark(x, y + 1)) == drawDark;
						lines.Append(top ? (bottom ? '█' : '▀') : (bottom ? '▄' : ' '));
					}
					if (colors)
						lines.Append("\u001b[0m");
					lines.Append(Environment.NewLine);
				}
				return lines.ToString();
			}
		}
	}
}
