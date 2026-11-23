using System;
using System.IO;

namespace Outracks.Simulator
{
	// WriteGuid lived in the device's MissingStuff.cs.
	public static class BinaryWriterGuidExtensions
	{
		public static void WriteGuid(this BinaryWriter writer, Guid guid)
		{
			writer.Write(guid.ToByteArray());
		}
	}
}
