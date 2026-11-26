using System;
using System.Collections.Generic;
using System.IO;
using Outracks;
using Uno.Collections;

namespace Fuse.Preview
{
	static class BinaryEncoding
	{
		public static void WriteArray<T>(this BinaryWriter streamWriter, IEnumerable<T> list, Action<BinaryWriter, T> write)
		{
			var array = list.ToArray();
			streamWriter.Write(array.Length);
			foreach (var i in array)
			{
				write(streamWriter, i);
			}
		}
	}
}