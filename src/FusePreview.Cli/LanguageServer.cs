using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using Fuse.Preview;

namespace FusePreview.Cli
{
	// 'fuse-preview lsp': a language server an editor starts for its UX files, over stdin and
	// stdout. It offers no language features. It only follows the cursor: editors ask for the
	// highlights of the symbol under the cursor whenever it moves (Zed, VS Code). The server
	// answers with the tag names editors highlight in XML, and has the running preview outline
	// the element the cursor is in.
	sealed class LanguageServer
	{
		readonly Stream _input;
		readonly Stream _output;
		readonly IElementHighlighter _highlighter;
		readonly object _writeLock = new object();

		// The text of each open document, by URI, as the editor last sent it.
		readonly Dictionary<string, string> _documents = new Dictionary<string, string>();

		// The latest cursor, for the worker; older ones are dropped.
		readonly object _cursorLock = new object();
		Cursor _cursor;
		bool _stopping;

		bool _shutdown;

		public LanguageServer(Stream input, Stream output, IElementHighlighter highlighter)
		{
			_input = input;
			_output = output;
			_highlighter = highlighter;
		}

		public static int Run()
		{
			var output = Console.OpenStandardOutput();
			// stdout carries the protocol; anything printed goes to the editor's log instead.
			Console.SetOut(Console.Error);
			using (var highlighter = new PreviewHighlighter(message => Console.Error.WriteLine(message)))
				return new LanguageServer(Console.OpenStandardInput(), output, highlighter).Serve();
		}

		// Answers until the editor says exit or closes stdin. Returns the exit code: 0 after a
		// shutdown request, as LSP asks.
		public int Serve()
		{
			var worker = new Thread(Highlight) { IsBackground = true, Name = "Highlight" };
			worker.Start();
			try
			{
				string message;
				while ((message = ReadMessage()) != null)
				{
					if (!Handle(message))
						break;
				}
			}
			finally
			{
				lock (_cursorLock)
				{
					_stopping = true;
					Monitor.Pulse(_cursorLock);
				}
				worker.Join();
			}
			return _shutdown ? 0 : 1;
		}

		// False on exit.
		bool Handle(string message)
		{
			JsonDocument json;
			try
			{
				json = JsonDocument.Parse(message);
			}
			catch (JsonException)
			{
				return true;
			}

			using (json)
			{
				var root = json.RootElement;
				var method = root.TryGetProperty("method", out var m) ? m.GetString() : null;
				var hasId = root.TryGetProperty("id", out var id);
				var parameters = root.TryGetProperty("params", out var p) ? p : default;

				switch (method)
				{
					case "initialize":
						Reply(id, new
						{
							capabilities = new
							{
								textDocumentSync = new { openClose = true, change = 1 },
								documentHighlightProvider = true,
							},
							serverInfo = new { name = "fuse-preview" },
						});
						return true;

					case "shutdown":
						_shutdown = true;
						Reply(id, null);
						return true;

					case "exit":
						return false;

					case "textDocument/didOpen":
						{
							var document = parameters.GetProperty("textDocument");
							lock (_documents)
								_documents[document.GetProperty("uri").GetString()] = document.GetProperty("text").GetString();
							return true;
						}

					case "textDocument/didChange":
						{
							// Full sync: the last change is the whole text.
							var changes = parameters.GetProperty("contentChanges");
							var count = changes.GetArrayLength();
							if (count > 0)
								lock (_documents)
									_documents[parameters.GetProperty("textDocument").GetProperty("uri").GetString()] =
										changes[count - 1].GetProperty("text").GetString();
							return true;
						}

					case "textDocument/didClose":
						lock (_documents)
							_documents.Remove(parameters.GetProperty("textDocument").GetProperty("uri").GetString());
						return true;

					case "textDocument/documentHighlight":
						{
							var uri = parameters.GetProperty("textDocument").GetProperty("uri").GetString();
							var position = parameters.GetProperty("position");
							var line = position.GetProperty("line").GetInt32() + 1;
							string text;
							lock (_documents)
								_documents.TryGetValue(uri, out text);
							if (text == null)
							{
								Reply(id, Array.Empty<object>());
								return true;
							}

							// What editors highlight in XML (and the server they would ask
							// otherwise does): the tag name under the cursor and its pair.
							var column = position.GetProperty("character").GetInt32() + 1;
							Reply(id, UxElement.TagNames(text, line, column).Select(name => new
							{
								range = new
								{
									start = new { line = name.Line - 1, character = name.Column - 1 },
									end = new { line = name.Line - 1, character = name.Column - 1 + name.Length },
								},
							}).ToArray());
							Post(new Cursor(uri, line, text));
							return true;
						}

					default:
						// Requests this server does not offer; notifications are ignored.
						if (hasId && method != null)
							ReplyError(id, -32601, "Unhandled method " + method);
						return true;
				}
			}
		}

		void Post(Cursor cursor)
		{
			lock (_cursorLock)
			{
				_cursor = cursor;
				Monitor.Pulse(_cursorLock);
			}
		}

		// Sends cursors to the preview one at a time, so a slow or absent preview does not hold
		// up the editor's requests.
		void Highlight()
		{
			while (true)
			{
				Cursor cursor;
				lock (_cursorLock)
				{
					while (_cursor == null && !_stopping)
						Monitor.Wait(_cursorLock);
					// The last cursor is still sent, e.g. one the editor sent just before exit.
					if (_cursor == null)
						return;
					cursor = _cursor;
					_cursor = null;
				}

				try
				{
					var file = FileOf(cursor.Uri);
					if (file != null && file.EndsWith(".ux", StringComparison.OrdinalIgnoreCase))
						_highlighter.Highlight(file, cursor.Line, cursor.Text);
				}
				catch (Exception e)
				{
					Console.Error.WriteLine("fuse-preview lsp: " + e.Message);
				}
			}
		}

		static string FileOf(string uri) =>
			Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile ? parsed.LocalPath : null;

		void Reply(JsonElement id, object result) =>
			Write(new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });

		void ReplyError(JsonElement id, int code, string message) =>
			Write(new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new { code, message } });

		void Write(object message)
		{
			var body = JsonSerializer.SerializeToUtf8Bytes(message);
			var header = Encoding.ASCII.GetBytes("Content-Length: " + body.Length.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n");
			lock (_writeLock)
			{
				_output.Write(header, 0, header.Length);
				_output.Write(body, 0, body.Length);
				_output.Flush();
			}
		}

		// The next message's body, or null at the end of the input.
		string ReadMessage()
		{
			var length = -1;
			while (true)
			{
				var line = ReadHeaderLine();
				if (line == null)
					return null;
				if (line.Length == 0)
					break;
				var colon = line.IndexOf(':');
				if (colon > 0 && line.Substring(0, colon).Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
					int.TryParse(line.Substring(colon + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out length);
			}
			if (length < 0)
				return "";

			var body = new byte[length];
			var read = 0;
			while (read < length)
			{
				var n = _input.Read(body, read, length - read);
				if (n == 0)
					return null;
				read += n;
			}
			return Encoding.UTF8.GetString(body);
		}

		string ReadHeaderLine()
		{
			var line = new StringBuilder();
			while (true)
			{
				var b = _input.ReadByte();
				if (b < 0)
					return null;
				if (b == '\n')
					return line.ToString().TrimEnd('\r');
				line.Append((char)b);
			}
		}

		sealed class Cursor
		{
			public readonly string Uri;
			public readonly int Line;
			public readonly string Text;

			public Cursor(string uri, int line, string text)
			{
				Uri = uri;
				Line = line;
				Text = text;
			}
		}
	}

	interface IElementHighlighter
	{
		// file is a full path; line is from 1, in text, the editor's text of the file.
		void Highlight(string file, int line, string text);
	}

	// Has the preview running for the file's project outline the element at a line. Keeps one
	// connection to each project's preview, connecting again when the preview was restarted.
	// Nothing is shown when no preview is running.
	sealed class PreviewHighlighter : IElementHighlighter, IDisposable
	{
		readonly Action<string> _log;
		readonly Dictionary<string, PreviewControlClient> _clients = new Dictionary<string, PreviewControlClient>();
		string _lastProblem;

		public PreviewHighlighter(Action<string> log)
		{
			_log = log;
		}

		public void Highlight(string file, int line, string text)
		{
			var project = ProjectLocator.Find(null, Path.GetDirectoryName(file), out _);
			if (project == null)
				return;

			string saved;
			try
			{
				saved = File.ReadAllText(file);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				return;
			}

			// The preview shows the saved file; unsaved edits may have moved the element.
			var savedLine = UxElement.SavedLine(text, saved, line);
			if (savedLine == null)
				return;

			for (var attempt = 0; attempt < 2; ++attempt)
			{
				try
				{
					var reply = ClientFor(project).Highlight(file, savedLine.Value);
					Report(reply.Succeeded ? null : reply.Message);
					return;
				}
				catch (PreviewControlException e)
				{
					Forget(project);
					if (attempt == 1)
						Report(e.Message);
				}
			}
		}

		// Logs a problem once, not at every cursor move.
		void Report(string problem)
		{
			if (problem != null && problem != _lastProblem)
				_log(problem);
			_lastProblem = problem;
		}

		PreviewControlClient ClientFor(string project)
		{
			if (_clients.TryGetValue(project, out var client) && client.IsConnected)
				return client;
			Forget(project);
			client = PreviewControlClient.Connect(project, TimeSpan.FromSeconds(2));
			_clients[project] = client;
			return client;
		}

		void Forget(string project)
		{
			if (_clients.TryGetValue(project, out var client))
			{
				client.Dispose();
				_clients.Remove(project);
			}
		}

		public void Dispose()
		{
			foreach (var client in _clients.Values)
				client.Dispose();
			_clients.Clear();
		}
	}
}
