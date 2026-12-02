using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// From an app while the dashboard is open (PreviewCommand.Metrics): a network request made
	// with Uno.Net.Http (the JavaScript's fetch and XMLHttpRequest, images...), as JSON, twice: when it
	// starts {"id","method","url","started","requestHeaders","requestBody"}, and when it ends
	// {"id","status","statusText","duration","responseHeaders","responseBody","size","failed"}.
	public sealed class AppNetwork : IBinaryMessage
	{
		public static readonly string MessageType = "AppNetwork";

		public string Type { get { return MessageType; } }

		public string Json { get; private set; }

		public AppNetwork(string json)
		{
			Json = json;
		}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(Json ?? "");
		}

		public static AppNetwork ReadDataFrom(BinaryReader reader)
		{
			return new AppNetwork(reader.ReadString());
		}
	}
}
