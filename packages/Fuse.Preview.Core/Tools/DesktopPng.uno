using Uno;
using Uno.Compiler.ExportTargetInterop;
using Uno.IO;
using Uno.Runtime.InteropServices;

namespace Outracks.Simulator.Client
{
	using DesktopImaging;

	// The Windows loader already uses System.Drawing for Fuse.Drawing.Surface.
	// Use its PNG encoder in memory, without writing a file or shelling out.
	extern(DOTNET) static class DesktopPng
	{
		public static string Capture(int width, int height, float density)
		{
			if (density <= 0)
				density = 1;
			var w = (int)Math.Max(1.0f, Math.Floor(width / density + 0.5f));
			var h = (int)Math.Max(1.0f, Math.Floor(height / density + 0.5f));
			if (width <= 0 || height <= 0 || (long)width * height > 16777216 || (long)w * h > 16777216)
				return null;

			var pixels = new byte[width * height * 4];
			OpenGL.GL.ReadPixels(0, 0, width, height, OpenGL.GLPixelFormat.Rgba, OpenGL.GLPixelType.UnsignedByte, pixels);

			// GL supplies bottom-up RGBA. GDI+ takes BGRA, and the desktop
			// framebuffer's alpha channel need not be opaque.
			for (int i = 0; i < pixels.Length; i += 4)
			{
				var red = pixels[i];
				pixels[i] = pixels[i + 2];
				pixels[i + 2] = red;
				pixels[i + 3] = 255;
			}

			string result = null;
			var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
			try
			{
				using (var image = new Bitmap(width, height, width * 4, PixelFormat.Format32bppArgb, handle.AddrOfPinnedObject()))
				using (var stream = new MemoryStream())
				{
					image.RotateFlip(RotateFlipType.RotateNoneFlipY);
					if (width == w && height == h)
						image.Save(stream, ImageFormat.Png);
					else
					{
						// Match the logical point coordinates used by get_element_tree and tap.
						using (var scaled = new Bitmap(image, w, h))
							scaled.Save(stream, ImageFormat.Png);
					}
					result = Convert.ToBase64String(stream.GetBuffer(), 0, (int)stream.Length);
				}
			}
			finally
			{
				handle.Free();
			}
			return result;
		}
	}

	namespace DesktopImaging
	{
		[DotNetType("System.Drawing.Image")]
		extern(DOTNET) abstract class Image : IDisposable
		{
			public extern void RotateFlip(RotateFlipType type);
			public extern void Save(Stream stream, ImageFormat format);
			public extern void Dispose();
		}

		[DotNetType("System.Drawing.Bitmap")]
		extern(DOTNET) sealed class Bitmap : Image
		{
			public extern Bitmap(int width, int height, int stride, PixelFormat format, IntPtr scan0);
			public extern Bitmap(Image original, int width, int height);
		}

		[DotNetType("System.Drawing.Imaging.PixelFormat")]
		extern(DOTNET) enum PixelFormat { Format32bppArgb = 2498570 }

		[DotNetType("System.Drawing.RotateFlipType")]
		extern(DOTNET) enum RotateFlipType { RotateNoneFlipY = 6 }

		[DotNetType("System.Drawing.Imaging.ImageFormat")]
		extern(DOTNET) sealed class ImageFormat
		{
			public static extern ImageFormat Png { get; }
		}

		[DotNetType("System.Convert")]
		extern(DOTNET) static class Convert
		{
			public static extern string ToBase64String(byte[] data, int offset, int length);
		}
	}
}
