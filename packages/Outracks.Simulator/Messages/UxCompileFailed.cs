using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// Sent to the apps when the UX does not compile, so they can show why. Each issue is one
	// line, e.g. "MainView.ux:12: error: ...". The next BytecodeGenerated means it compiles again.
	public sealed class UxCompileFailed : IBinaryMessage
	{
		public static readonly string MessageType = "UxCompileFailed";

		public string Type { get { return MessageType; } }

		public string[] Issues { get; private set; }

		public UxCompileFailed(string[] issues)
		{
			Issues = issues;
		}

		UxCompileFailed() {}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(Issues.Length);
			for (var i = 0; i < Issues.Length; ++i)
				writer.Write(Issues[i]);
		}

		public static UxCompileFailed ReadDataFrom(BinaryReader reader)
		{
			var issues = new string[reader.ReadInt32()];
			for (var i = 0; i < issues.Length; ++i)
				issues[i] = reader.ReadString();
			return new UxCompileFailed(issues);
		}
	}
}
