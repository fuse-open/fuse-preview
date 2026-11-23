using System;
using System.IO;

namespace Outracks.Simulator
{
	// Host flavour of the helper that lives in the device's MissingStuff.cs.
	public static class Serialization
	{
		public static Func<BinaryReader, string> ReadString = _ReadString;

		public static string _ReadString(this BinaryReader reader)
		{
			return reader.ReadString();
		}
	}
}
