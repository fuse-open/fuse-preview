using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// From an app while the dashboard is open (PreviewCommand.Metrics): an entry of the network
	// tab, new or added to, as JSON with its "id". A request made with Uno.Net.Http (the
	// JavaScript's fetch and XMLHttpRequest, images...) comes twice: when it starts
	// {"id","method","url","started","requestHeaders","requestBody"}, and when it ends
	// {"id","status","statusText","duration","responseHeaders","responseBody","size","failed"}.
	// A WebSocket comes when it connects {"id","kind":"websocket","method","url","started",
	// "requestHeaders"}, with "status", "statusText" and "late" if it was open already; then
	// when it opens {"status","statusText"}, for each message {"message":{"t","out","binary",
	// "size","text"}}, and when it fails {"failed","statusText","duration"} or closes
	// {"closed","statusText","duration"}.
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
