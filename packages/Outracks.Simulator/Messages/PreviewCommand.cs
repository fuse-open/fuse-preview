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
		public const string Design = "design";
		public const string DesignOn = "design-on";
		public const string DesignOff = "design-off";
		// From a control tool, not sent to apps: after the host's answer, the connection gets
		// the project's problems (ProjectIssues) and the elements tapped in design mode
		// (SourceShown), until it closes, and takes no more commands.
		public const string Subscribe = "subscribe";

		// Debugging aids the apps show while they are on, each turned on with "<name>-on" and
		// off with "<name>-off": every element's bounds, a frame rate counter, a log of the
		// triggers that turn on and off, and a log of the network requests.
		public const string Bounds = "bounds";
		public const string Performance = "perf";
		public const string Triggers = "triggers";
		public const string Network = "network";
		// Not an aid the apps show: while it is on (the dashboard is open), they send AppMetrics
		// once a second, and AppNetwork for each network request.
		public const string Metrics = "metrics";
		public const string OnSuffix = "-on";
		public const string OffSuffix = "-off";

		public string Type { get { return MessageType; } }

		public string Name { get; private set; }

		public PreviewCommand(string name)
		{
			Name = name;
		}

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
