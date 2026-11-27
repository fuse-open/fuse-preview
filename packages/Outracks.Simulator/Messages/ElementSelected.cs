using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// From an app in design mode: the element tapped, by the UX it was made from. File is the
	// element's SourceFileName (relative to the project, with '/'), Line the line its tag
	// starts on. The host outlines it in every app and tells the editors (control tools that
	// subscribed) to show that line.
	public sealed class ElementSelected : IBinaryMessage
	{
		public static readonly string MessageType = "ElementSelected";

		public string Type { get { return MessageType; } }

		public string File { get; private set; }
		public int Line { get; private set; }

		public ElementSelected(string file, int line)
		{
			File = file;
			Line = line;
		}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(File ?? "");
			writer.Write(Line);
		}

		public static ElementSelected ReadDataFrom(BinaryReader reader)
		{
			var file = reader.ReadString();
			var line = reader.ReadInt32();
			return new ElementSelected(file, line);
		}
	}
}
