using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// A command from the fuse-preview terminal to every connected app, e.g. to open the
	// developer menu. Apps that do not know a command ignore it.
	public sealed class PreviewCommand : IBinaryMessage
	{
		public static readonly string MessageType = "PreviewCommand";

		public const string OpenMenu = "open-menu";
		public const string Restart = "restart";
		// Design mode: the app ignores touches, and shows what Highlight points at.
		public const string DesignOn = "design-on";
		public const string DesignOff = "design-off";
		// From a control tool, not sent to apps: after the host's answer, the connection gets
		// the project's problems (ProjectIssues) and the elements tapped in design mode
		// (SourceShown), until it closes, and takes no more commands.
		public const string Subscribe = "subscribe";

		public string Type { get { return MessageType; } }

		public string Name { get; private set; }

		public PreviewCommand(string name)
		{
			Name = name;
		}

		PreviewCommand() {}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(Name);
		}

		public static PreviewCommand ReadDataFrom(BinaryReader reader)
		{
			return new PreviewCommand(reader.ReadString());
		}
	}
}
