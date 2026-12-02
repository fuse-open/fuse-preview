using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// From an app, once a second while the metrics are on (PreviewCommand.Metrics, while the
	// dashboard is open): how much memory it uses, how smoothly it ran over that second, and
	// how many elements it has. Memory is in megabytes, -1 where the platform does not tell.
	public sealed class AppMetrics : IBinaryMessage
	{
		public static readonly string MessageType = "AppMetrics";

		public string Type { get { return MessageType; } }

		public string Device { get; private set; }
		public double Memory { get; private set; }
		public double Fps { get; private set; }
		// The longest frame, in milliseconds, and the frames slower than 30 fps.
		public double Longest { get; private set; }
		public int Slow { get; private set; }
		public int Elements { get; private set; }

		public AppMetrics(string device, double memory, double fps, double longest, int slow, int elements)
		{
			Device = device;
			Memory = memory;
			Fps = fps;
			Longest = longest;
			Slow = slow;
			Elements = elements;
		}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(Device ?? "");
			writer.Write(Memory);
			writer.Write(Fps);
			writer.Write(Longest);
			writer.Write(Slow);
			writer.Write(Elements);
		}

		public static AppMetrics ReadDataFrom(BinaryReader reader)
		{
			var device = reader.ReadString();
			var memory = reader.ReadDouble();
			var fps = reader.ReadDouble();
			var longest = reader.ReadDouble();
			var slow = reader.ReadInt32();
			var elements = reader.ReadInt32();
			return new AppMetrics(device, memory, fps, longest, slow, elements);
		}
	}
}
