using Uno;
using Uno.Collections;
using Fuse.WebSocket;

namespace Outracks.Simulator.Client
{
	using Protocol;

	// Reports the app's WebSockets to the host while the dashboard is open (AppNetwork), as
	// HttpReport does requests: each socket is one entry, and each message adds to it.
	// Fuse.WebSockets calls it only in preview builds (WebSocketObserver); it is left out for a
	// fuselibs without it (FUSE_PREVIEW_WEBSOCKETS, which the host defines when the hook is there).
	extern(FUSE_PREVIEW_WEBSOCKETS) sealed class WebSocketReport : IWebSocketObserver
	{
		public static readonly WebSocketReport Instance = new WebSocketReport();

		// Messages are cut here.
		const int Limit = 4096;

		readonly object _lock = new object();
		readonly Dictionary<WebSocketClient, Socket> _sockets = new Dictionary<WebSocketClient, Socket>();
		int _next;

		sealed class Socket
		{
			public string Id;
			public double At;
			public bool Failed;
		}

		public static void Set(bool on)
		{
			WebSocketObserver.Current = on ? Instance : null;
		}

		public void Connecting(WebSocketClient socket)
		{
			Find(socket, true);
		}

		public void Opened(WebSocketClient socket)
		{
			var s = Find(socket, false);
			Send(s, ",\"status\":101,\"statusText\":\"open\"");
		}

		public void Message(WebSocketClient socket, bool outgoing, string text, byte[] data)
		{
			var s = Find(socket, false);
			var size = text != null ? Uno.Text.Utf8.GetBytes(text).Length : data != null ? data.Length : 0;
			string shown;
			if (text == null)
				shown = "(binary, " + size + " bytes)";
			else if (text.Length > Limit)
				shown = text.Substring(0, Limit) + "\n... (" + text.Length + " characters in all)";
			else
				shown = text;
			Send(s, ",\"message\":{\"t\":" + Math.Floor(NetworkLog.Now - s.At)
				+ ",\"out\":" + (outgoing ? "true" : "false")
				+ ",\"binary\":" + (text == null ? "true" : "false")
				+ ",\"size\":" + size
				+ ",\"text\":" + AppQueries.Quote(shown) + "}");
		}

		public void Failed(WebSocketClient socket, string error)
		{
			var s = Find(socket, false);
			s.Failed = true;
			Send(s, ",\"failed\":true,\"statusText\":" + AppQueries.Quote(string.IsNullOrEmpty(error) ? "failed" : error)
				+ ",\"duration\":" + Math.Floor(NetworkLog.Now - s.At));
		}

		// A socket that failed is closed after; its error stays.
		public void Closed(WebSocketClient socket)
		{
			var s = Find(socket, false);
			lock (_lock)
				_sockets.Remove(socket);
			if (!s.Failed)
				Send(s, ",\"closed\":true,\"statusText\":\"closed\",\"duration\":" + Math.Floor(NetworkLog.Now - s.At));
		}

		// The socket's entry; one seen first now, as it was opened before the dashboard was,
		// is reported from here on.
		Socket Find(WebSocketClient socket, bool connecting)
		{
			Socket s = null;
			lock (_lock)
			{
				if (_sockets.TryGetValue(socket, out s))
					return s;
				s = new Socket();
				s.Id = "ws-" + (++_next);
				s.At = NetworkLog.Now;
				_sockets[socket] = s;
			}

			var protocols = "";
			foreach (var p in socket.Protocols)
				protocols += (protocols.Length > 0 ? ", " : "") + p;
			Application.Instance.SendToHost(new AppNetwork("{\"id\":" + AppQueries.Quote(s.Id)
				+ ",\"kind\":\"websocket\",\"method\":\"GET\""
				+ ",\"url\":" + AppQueries.Quote(socket.Uri)
				+ ",\"started\":" + Math.Floor(s.At)
				+ ",\"requestHeaders\":" + (protocols.Length > 0 ? "{\"Sec-WebSocket-Protocol\":" + AppQueries.Quote(protocols) + "}" : "{}")
				+ (connecting ? "" : ",\"status\":101,\"statusText\":\"open\",\"late\":true") + "}"));
			return s;
		}

		static void Send(Socket s, string fields)
		{
			Application.Instance.SendToHost(new AppNetwork("{\"id\":" + AppQueries.Quote(s.Id) + fields + "}"));
		}
	}
}
