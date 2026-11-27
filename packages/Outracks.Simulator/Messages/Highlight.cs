using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// Points at the UX elements written on a line of a UX file, e.g. where the cursor is in an
	// editor. In design mode the app outlines every element on screen that was made from it.
	// A control tool sends the file's absolute path to the host; the host forwards the name the
	// elements carry as their SourceFileName (relative to the project, with '/'). An empty File
	// clears the highlight. The host also reads the file, so the apps get the line of the
	// element around the one asked for, its name as written (the preview creates a ux:Class
	// as its base type, so the app cannot tell), and for a ux:Class the line its definition
	// ends on, so the app can find the class's instances by their contents.
	public sealed class Highlight : IBinaryMessage
	{
		public static readonly string MessageType = "Highlight";

		public string Type { get { return MessageType; } }

		public string File { get; private set; }
		public int Line { get; private set; }
		public string Name { get; private set; }
		public int ClassEndLine { get; private set; }

		public Highlight(string file, int line)
			: this(file, line, "", 0)
		{
		}

		public Highlight(string file, int line, string name, int classEndLine)
		{
			File = file;
			Line = line;
			Name = name;
			ClassEndLine = classEndLine;
		}

		public bool IsClear
		{
			get { return string.IsNullOrEmpty(File); }
		}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(File ?? "");
			writer.Write(Line);
			writer.Write(Name ?? "");
			writer.Write(ClassEndLine);
		}

		public static Highlight ReadDataFrom(BinaryReader reader)
		{
			var file = reader.ReadString();
			var line = reader.ReadInt32();
			var name = reader.ReadString();
			var classEndLine = reader.ReadInt32();
			return new Highlight(file, line, name, classEndLine);
		}
	}
}
