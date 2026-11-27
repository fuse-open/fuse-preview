using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// Sent to the apps while the app is rebuilt because code the UX cannot reload changed, e.g.
	// a .uno file. Building lists the files that changed, Failed the build errors, one per line;
	// Done means the build is over and the apps are installed again. Apps that do not know
	// this message ignore it.
	public sealed class AppRebuild : IBinaryMessage
	{
		public static readonly string MessageType = "AppRebuild";

		public const string Building = "building";
		public const string Failed = "failed";
		public const string Done = "done";

		public string Type { get { return MessageType; } }

		public string State { get; private set; }

		public string[] Lines { get; private set; }

		public AppRebuild(string state, string[] lines)
		{
			State = state;
			Lines = lines;
		}

		AppRebuild() {}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(State);
			writer.Write(Lines.Length);
			for (var i = 0; i < Lines.Length; ++i)
				writer.Write(Lines[i]);
		}

		public static AppRebuild ReadDataFrom(BinaryReader reader)
		{
			var state = reader.ReadString();
			var lines = new string[reader.ReadInt32()];
			for (var i = 0; i < lines.Length; ++i)
				lines[i] = reader.ReadString();
			return new AppRebuild(state, lines);
		}
	}
}
