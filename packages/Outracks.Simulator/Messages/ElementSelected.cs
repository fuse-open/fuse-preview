using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// From an app in design mode: the element tapped, by the UX it was made from. File is the
	// element's SourceFileName (relative to the project, with '/'), Line the line its tag
	// starts on, and Path where it is in the app's tree ("0/2/1"; empty from apps older than
	// it). The app outlines the element itself; the host outlines its line in the other apps,
	// tells the editors (control tools that subscribed) to show that line and the dashboard to
	// select the element.
	public sealed class ElementSelected : IBinaryMessage
	{
		public static readonly string MessageType = "ElementSelected";

		public string Type { get { return MessageType; } }

		public string File { get; private set; }
		public int Line { get; private set; }
		public string Path { get; private set; }

		public ElementSelected(string file, int line, string path)
		{
			File = file;
			Line = line;
			Path = path;
		}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(File ?? "");
			writer.Write(Line);
			writer.Write(Path ?? "");
		}

		// The path comes last, so older hosts read the rest and leave it.
		public static ElementSelected ReadDataFrom(BinaryReader reader)
		{
			var file = reader.ReadString();
			var line = reader.ReadInt32();
			var path = reader.BaseStream.Position < reader.BaseStream.Length ? reader.ReadString() : "";
			return new ElementSelected(file, line, path);
		}
	}
}
