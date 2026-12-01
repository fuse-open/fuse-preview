using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace FusePreview.Cli
{
	// Draws numbered boxes on a screenshot, one per element an agent can act on, so it can name
	// one by its number ('tap {"mark": 3}'). Reads and writes the PNGs the apps take: 8-bit RGB
	// or 16-bit RGB or RGBA, not interlaced.
	static class ScreenshotMarks
	{
		public readonly struct Mark
		{
			public readonly int Number;
			public readonly double X, Y, W, H;
			// Badge at the top right, for what holds other marks (a list, pages), whose own
			// badge would be under the first one's.
			public readonly bool Right;

			public Mark(int number, double x, double y, double w, double h, bool right = false)
			{
				Right = right;
				Number = number;
				X = x;
				Y = y;
				W = w;
				H = h;
			}
		}

		// The PNG with the marks drawn, or null if it is not a kind of PNG this reads.
		public static byte[] Draw(byte[] png, IReadOnlyList<Mark> marks)
		{
			var image = Image.Read(png);
			if (image == null)
				return null;
			foreach (var mark in marks)
				image.DrawMark(mark);
			return image.Write();
		}

		// For tests: a PNG of the pixels, and the pixels of a PNG (null if not read).
		internal static byte[] Encode(int width, int height, byte[] rgba) => new Image(width, height, rgba).Write();

		internal static byte[] Decode(byte[] png, out int width, out int height)
		{
			var image = Image.Read(png);
			width = image?.Width ?? 0;
			height = image?.Height ?? 0;
			return image?.Pixels;
		}

		static readonly byte[][] Colors =
		{
			new byte[] { 233, 30, 99 },
			new byte[] { 33, 150, 243 },
			new byte[] { 255, 152, 0 },
			new byte[] { 0, 150, 136 },
		};

		// 3×5 digits, a row at a time, the leftmost pixel in the highest of three bits.
		static readonly int[][] Digits =
		{
			new[] { 7, 5, 5, 5, 7 }, new[] { 2, 6, 2, 2, 7 }, new[] { 7, 1, 7, 4, 7 }, new[] { 7, 1, 7, 1, 7 },
			new[] { 5, 5, 7, 1, 1 }, new[] { 7, 4, 7, 1, 7 }, new[] { 7, 4, 7, 5, 7 }, new[] { 7, 1, 1, 1, 1 },
			new[] { 7, 5, 7, 5, 7 }, new[] { 7, 5, 7, 1, 7 },
		};

		const int Scale = 3;

		sealed class Image
		{
			readonly int _width, _height;
			readonly byte[] _rgba;

			public int Width => _width;
			public int Height => _height;
			public byte[] Pixels => _rgba;

			public Image(int width, int height, byte[] rgba)
			{
				_width = width;
				_height = height;
				_rgba = rgba;
			}

			public static Image Read(byte[] png)
			{
				if (png.Length < 8 || png[0] != 0x89 || png[1] != (byte)'P')
					return null;

				int width = 0, height = 0, colorType = -1, bitDepth = 8;
				var data = new MemoryStream();
				var at = 8;
				while (at + 8 <= png.Length)
				{
					var length = BigEndian(png, at);
					var type = System.Text.Encoding.ASCII.GetString(png, at + 4, 4);
					var body = at + 8;
					if (length < 0 || body + length > png.Length)
						return null;
					if (type == "IHDR")
					{
						width = BigEndian(png, body);
						height = BigEndian(png, body + 4);
						bitDepth = png[body + 8];
						colorType = png[body + 9];
						var interlace = png[body + 12];
						if ((bitDepth != 8 && bitDepth != 16) || interlace != 0 || (colorType != 2 && colorType != 6))
							return null;
					}
					else if (type == "IDAT")
						data.Write(png, body, length);
					else if (type == "IEND")
						break;
					at = body + length + 4;
				}
				if (width <= 0 || height <= 0 || colorType < 0)
					return null;

				var channels = colorType == 6 ? 4 : 3;
				// Bytes a pixel; of 16-bit samples, the high byte is kept.
				var bytes = bitDepth / 8;
				var pixel = channels * bytes;
				var stride = width * pixel;
				var raw = new byte[height * (stride + 1)];
				data.Position = 0;
				using (var inflate = new ZLibStream(data, CompressionMode.Decompress))
				{
					var read = 0;
					while (read < raw.Length)
					{
						var n = inflate.Read(raw, read, raw.Length - read);
						if (n == 0)
							return null;
						read += n;
					}
				}

				var rgba = new byte[width * height * 4];
				var previous = new byte[stride];
				var row = new byte[stride];
				for (var y = 0; y < height; y++)
				{
					var filter = raw[y * (stride + 1)];
					Array.Copy(raw, y * (stride + 1) + 1, row, 0, stride);
					if (!Unfilter(filter, row, previous, pixel))
						return null;
					for (var x = 0; x < width; x++)
					{
						var o = (y * width + x) * 4;
						var p = x * pixel;
						rgba[o] = row[p];
						rgba[o + 1] = row[p + bytes];
						rgba[o + 2] = row[p + 2 * bytes];
						rgba[o + 3] = channels == 4 ? row[p + 3 * bytes] : (byte)255;
					}
					var swap = previous;
					previous = row;
					row = swap;
				}
				return new Image(width, height, rgba);
			}

			static bool Unfilter(byte filter, byte[] row, byte[] above, int bpp)
			{
				for (var i = 0; i < row.Length; i++)
				{
					int left = i >= bpp ? row[i - bpp] : 0;
					int up = above[i];
					int upLeft = i >= bpp ? above[i - bpp] : 0;
					int add;
					switch (filter)
					{
						case 0: add = 0; break;
						case 1: add = left; break;
						case 2: add = up; break;
						case 3: add = (left + up) / 2; break;
						case 4: add = Paeth(left, up, upLeft); break;
						default: return false;
					}
					row[i] = (byte)(row[i] + add);
				}
				return true;
			}

			static int Paeth(int a, int b, int c)
			{
				var p = a + b - c;
				int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
				return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
			}

			public byte[] Write()
			{
				var stride = _width * 4;
				var raw = new byte[_height * (stride + 1)];
				for (var y = 0; y < _height; y++)
					Array.Copy(_rgba, y * stride, raw, y * (stride + 1) + 1, stride);

				var compressed = new MemoryStream();
				using (var deflate = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
					deflate.Write(raw, 0, raw.Length);

				var png = new MemoryStream();
				png.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 });
				var header = new byte[13];
				PutBigEndian(header, 0, _width);
				PutBigEndian(header, 4, _height);
				header[8] = 8;
				header[9] = 6;
				Chunk(png, "IHDR", header);
				Chunk(png, "IDAT", compressed.ToArray());
				Chunk(png, "IEND", new byte[0]);
				return png.ToArray();
			}

			// A two-pixel box around the element, and its number in a badge at its top left.
			public void DrawMark(Mark mark)
			{
				var color = Colors[(mark.Number - 1) % Colors.Length];
				int x0 = (int)Math.Round(mark.X), y0 = (int)Math.Round(mark.Y);
				int x1 = (int)Math.Round(mark.X + mark.W) - 1, y1 = (int)Math.Round(mark.Y + mark.H) - 1;
				for (var t = 0; t < 2; t++)
				{
					Fill(x0, y0 + t, x1, y0 + t, color);
					Fill(x0, y1 - t, x1, y1 - t, color);
					Fill(x0 + t, y0, x0 + t, y1, color);
					Fill(x1 - t, y0, x1 - t, y1, color);
				}

				var text = mark.Number.ToString();
				// Two scaled pixels of padding around digits 3 wide with 1 between them, 5 high.
				var badgeW = text.Length * 4 * Scale + 3 * Scale;
				var badgeH = 5 * Scale + 4 * Scale;
				var bx = Math.Clamp(mark.Right ? x1 + 1 - badgeW : x0, 0, Math.Max(0, _width - badgeW));
				var by = Math.Clamp(y0, 0, Math.Max(0, _height - badgeH));
				Fill(bx, by, bx + badgeW - 1, by + badgeH - 1, color);
				for (var i = 0; i < text.Length; i++)
					DrawDigit(bx + Scale * 2 + i * 4 * Scale, by + Scale * 2, text[i] - '0');
			}

			void DrawDigit(int left, int top, int digit)
			{
				var white = new byte[] { 255, 255, 255 };
				var rows = Digits[digit];
				for (var r = 0; r < 5; r++)
					for (var c = 0; c < 3; c++)
						if ((rows[r] & (4 >> c)) != 0)
							Fill(left + c * Scale, top + r * Scale, left + c * Scale + Scale - 1, top + r * Scale + Scale - 1, white);
			}

			void Fill(int x0, int y0, int x1, int y1, byte[] color)
			{
				x0 = Math.Max(x0, 0);
				y0 = Math.Max(y0, 0);
				x1 = Math.Min(x1, _width - 1);
				y1 = Math.Min(y1, _height - 1);
				for (var y = y0; y <= y1; y++)
					for (var x = x0; x <= x1; x++)
					{
						var o = (y * _width + x) * 4;
						_rgba[o] = color[0];
						_rgba[o + 1] = color[1];
						_rgba[o + 2] = color[2];
						_rgba[o + 3] = 255;
					}
			}
		}

		static int BigEndian(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];

		static void PutBigEndian(byte[] b, int at, int value)
		{
			b[at] = (byte)(value >> 24);
			b[at + 1] = (byte)(value >> 16);
			b[at + 2] = (byte)(value >> 8);
			b[at + 3] = (byte)value;
		}

		static void Chunk(Stream png, string type, byte[] data)
		{
			var header = new byte[8];
			PutBigEndian(header, 0, data.Length);
			System.Text.Encoding.ASCII.GetBytes(type, 0, 4, header, 4);
			png.Write(header, 0, 8);
			png.Write(data, 0, data.Length);
			var crc = Crc(header, 4, 4, 0xFFFFFFFFu);
			crc = Crc(data, 0, data.Length, crc) ^ 0xFFFFFFFFu;
			var tail = new byte[4];
			PutBigEndian(tail, 0, (int)crc);
			png.Write(tail, 0, 4);
		}

		static readonly uint[] CrcTable = MakeCrcTable();

		static uint[] MakeCrcTable()
		{
			var table = new uint[256];
			for (uint n = 0; n < 256; n++)
			{
				var c = n;
				for (var k = 0; k < 8; k++)
					c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
				table[n] = c;
			}
			return table;
		}

		static uint Crc(byte[] data, int start, int length, uint crc)
		{
			for (var i = start; i < start + length; i++)
				crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
			return crc;
		}
	}
}
