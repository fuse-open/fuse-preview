using Uno;
using Uno.Collections;
using Uno.Net.Http;
using Uno.Text;

namespace Outracks.Simulator.Client
{
	using Protocol;

	// Reports every request made with Uno.Net.Http to the host while the dashboard is open
	// (AppNetwork): the app's JavaScript (XMLHttpRequest, fetch) and what Fuse loads natively,
	// such as an <Image Url>. Uno calls it only in preview builds (HttpObserver).
	sealed class HttpReport : IHttpObserver
	{
		public static readonly HttpReport Instance = new HttpReport();

		// Bodies are cut here.
		const int Limit = 65536;
		const long UnixEpochTicks = 621355968000000000;

		readonly object _lock = new object();
		readonly Dictionary<HttpMessageHandlerRequest, Started> _started = new Dictionary<HttpMessageHandlerRequest, Started>();
		readonly string _run = ((long)Now % 1000000).ToString();
		int _next;

		sealed class Started
		{
			public string Id;
			public double At;
		}

		public static void Set(bool on)
		{
			HttpObserver.Current = on ? Instance : null;
		}

		// Milliseconds since 1970, as JavaScript's Date.now().
		internal static double Now
		{
			get { return (DateTime.UtcNow.Ticks - UnixEpochTicks) / 10000.0; }
		}

		public void Sent(HttpMessageHandlerRequest request, string[] headers, byte[] body)
		{
			var started = new Started();
			lock (_lock)
			{
				started.Id = _run + "-" + (++_next);
				_started[request] = started;
			}
			started.At = Now;

			var json = "{\"id\":" + AppQueries.Quote(started.Id)
				+ ",\"method\":" + AppQueries.Quote(request.Method)
				+ ",\"url\":" + AppQueries.Quote(request.Url)
				+ ",\"started\":" + Math.Floor(started.At)
				+ ",\"requestHeaders\":" + Headers(headers)
				+ ",\"requestBody\":" + Quoted(Body(body, Header(headers, "content-type"))) + "}";
			Application.Instance.SendToHost(new AppNetwork(json));
		}

		public void Ended(HttpMessageHandlerRequest request, HttpRequestState state, string error)
		{
			// Uno does not follow 'out' through the lock.
			Started started = null;
			lock (_lock)
			{
				if (!_started.TryGetValue(request, out started))
					return;
				_started.Remove(request);
			}

			var done = state == HttpRequestState.Done;
			var status = done ? request.GetResponseStatus() : 0;
			string body = null;
			var size = -1;
			if (done && request.HttpResponseType == HttpResponseType.String)
			{
				var text = request.GetResponseContentString();
				size = text.Length;
				body = text.Length > Limit ? text.Substring(0, Limit) + "\n... (" + text.Length + " characters in all)" : text;
			}
			else if (done && request.HttpResponseType == HttpResponseType.ByteArray)
			{
				var bytes = request.GetResponseContentByteArray();
				size = bytes.Length;
				body = Body(bytes, request.GetResponseHeader("Content-Type"));
			}

			var json = "{\"id\":" + AppQueries.Quote(started.Id)
				+ ",\"status\":" + status
				+ ",\"statusText\":" + AppQueries.Quote(done ? HttpStatusReasonPhrase.GetFromStatusCode(status) : Reason(state, error))
				+ ",\"duration\":" + Math.Floor(Now - started.At)
				+ ",\"responseHeaders\":" + AppQueries.Quote(done ? request.GetResponseHeaders() : "")
				+ ",\"responseBody\":" + Quoted(body)
				+ (size >= 0 ? ",\"size\":" + size : "")
				+ ",\"failed\":" + (done ? "false" : "true") + "}";
			Application.Instance.SendToHost(new AppNetwork(json));
		}

		static string Reason(HttpRequestState state, string error)
		{
			if (state == HttpRequestState.TimedOut)
				return "timed out";
			if (state == HttpRequestState.Aborted)
				return "aborted";
			return string.IsNullOrEmpty(error) ? "failed" : error;
		}

		// {"name":"value",...} of name, value, name, value...
		static string Headers(string[] headers)
		{
			var json = "{";
			for (var i = 0; i + 1 < headers.Length; i += 2)
				json += (i > 0 ? "," : "") + AppQueries.Quote(headers[i]) + ":" + AppQueries.Quote(headers[i + 1]);
			return json + "}";
		}

		static string Header(string[] headers, string name)
		{
			for (var i = 0; i + 1 < headers.Length; i += 2)
				if (headers[i].ToLower() == name)
					return headers[i + 1];
			return null;
		}

		// Text as UTF-8, up to the limit; anything else as its size.
		static string Body(byte[] bytes, string contentType)
		{
			if (bytes == null || bytes.Length == 0)
				return null;
			if (!IsText(contentType))
				return "(binary, " + bytes.Length + " bytes)";

			var count = Math.Min(bytes.Length, Limit);
			// Not in the middle of a character.
			while (count < bytes.Length && count > 0 && (bytes[count] & 0xC0) == 0x80)
				count--;
			var text = Utf8.GetString(bytes, 0, count);
			return count < bytes.Length ? text + "\n... (" + bytes.Length + " bytes in all)" : text;
		}

		static bool IsText(string contentType)
		{
			if (contentType == null)
				return false;
			var type = contentType.ToLower();
			return type.StartsWith("text/") || type.IndexOf("json") >= 0 || type.IndexOf("xml") >= 0
				|| type.IndexOf("javascript") >= 0 || type.IndexOf("x-www-form-urlencoded") >= 0;
		}

		static string Quoted(string text)
		{
			return text == null ? "null" : AppQueries.Quote(text);
		}
	}
}
