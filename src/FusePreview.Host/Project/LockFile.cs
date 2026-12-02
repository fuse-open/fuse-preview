using System;
using System.IO;

namespace Fuse.Preview
{
	// Held open while a preview builds into a directory, so a second preview of the same
	// project and target fails to take it instead of building into the same place.
	public sealed class LockFile : IDisposable
	{
		readonly FileStream _handle;

		public LockFile(string path)
		{
			_handle = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
			if (_handle.Length < 1)
			{
				_handle.WriteByte((byte)'f');
				_handle.Flush();
			}
			// FileShare.None already locks the file; FileStream.Lock is not supported on macOS.
			if (!OperatingSystem.IsMacOS())
				_handle.Lock(0, 1);
		}

		public void Dispose()
		{
			_handle.Dispose();
		}
	}
}
