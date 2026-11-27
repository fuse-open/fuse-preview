using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using Fuse.Preview;
using Outracks;

namespace FusePreview.Cli
{
	// 'fuse-preview lsp': a language server an editor starts for its UX files, over stdin and
	// stdout. It connects the editor to the preview running for a file's project:
	// - It follows the cursor: editors ask for the highlights of the symbol under the cursor
	//   whenever it moves (Zed, VS Code). The server answers with the tag names editors
	//   highlight in XML, and has the preview outline the element the cursor is in.
	// - It shows the project's problems that the preview knows of (UX and build errors, and
	//   what the apps report) as the editor's diagnostics.
	// - An element tapped in design mode is shown in the editor (window/showDocument).
	// - It completes, describes (hover) and goes to the definitions of UX tags, attributes and
	//   values, from the types of the project's last preview build (UxCatalog).
	sealed class LanguageServer
	{
		readonly Stream _input;
		readonly Stream _output;
		readonly IElementHighlighter _highlighter;
		readonly Func<string, string> _projectOf;
		readonly Func<string, Action<IBinaryMessage>, IDisposable> _listen;
		readonly object _writeLock = new object();

		// What the preview of each project with an open UX file sends, and the documents its
		// problems were last published for.
		readonly Dictionary<string, IDisposable> _listening = new Dictionary<string, IDisposable>();
		readonly Dictionary<string, List<string>> _published = new Dictionary<string, List<string>>();
		readonly UxLanguages _languages;
		bool _canShowDocument;
		bool _snippets;
		int _requestId;

		// The text of each open document, by URI, as the editor last sent it.
		readonly Dictionary<string, string> _documents = new Dictionary<string, string>();

		// The latest cursor, for the worker; older ones are dropped.
		readonly object _cursorLock = new object();
		Cursor _cursor;
		bool _stopping;

		bool _shutdown;

		/// <param name="projectOf">The project (.unoproj) of a UX file, or null.</param>
		/// <param name="listen">Calls back with what the preview of a project sends (ProjectIssues,
		/// SourceShown) until disposed; ProjectIssues with none when the preview stops.</param>
		public LanguageServer(Stream input, Stream output, IElementHighlighter highlighter,
			Func<string, string> projectOf = null, Func<string, Action<IBinaryMessage>, IDisposable> listen = null)
		{
			_input = input;
			_output = output;
			_highlighter = highlighter;
			_projectOf = projectOf;
			_listen = listen;
			_languages = projectOf != null ? new UxLanguages(projectOf, message => Console.Error.WriteLine(message)) : null;
		}

		public static int Run()
		{
			var output = Console.OpenStandardOutput();
			// stdout carries the protocol; anything printed goes to the editor's log instead.
			Console.SetOut(Console.Error);
			Action<string> log = message => Console.Error.WriteLine(message);
			using (var highlighter = new PreviewHighlighter(log))
				return new LanguageServer(Console.OpenStandardInput(), output, highlighter,
					file => ProjectLocator.Find(null, Path.GetDirectoryName(file), out _),
					(project, onEvent) => new PreviewListener(project, onEvent)).Serve();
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
				lock (_listening)
				{
					foreach (var listening in _listening.Values)
						listening.Dispose();
					_listening.Clear();
				}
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
				try
				{
					return Handle(method, hasId, id, parameters);
				}
				catch (Exception e) when (e is KeyNotFoundException || e is InvalidOperationException)
				{
					// Parameters missing or of the wrong kind.
					if (hasId)
						ReplyError(id, -32602, "Invalid parameters for " + method);
					return true;
				}
			}
		}

		bool Handle(string method, bool hasId, JsonElement id, JsonElement parameters)
		{
			switch (method)
			{
				case "initialize":
					_canShowDocument = parameters.ValueKind == JsonValueKind.Object
						&& parameters.TryGetProperty("capabilities", out var capabilities)
						&& capabilities.TryGetProperty("window", out var window)
						&& window.TryGetProperty("showDocument", out var showDocument)
						&& showDocument.TryGetProperty("support", out var support)
						&& support.ValueKind == JsonValueKind.True;
					_snippets = parameters.ValueKind == JsonValueKind.Object
						&& parameters.TryGetProperty("capabilities", out var c)
						&& c.TryGetProperty("textDocument", out var td)
						&& td.TryGetProperty("completion", out var completion)
						&& completion.TryGetProperty("completionItem", out var item)
						&& item.TryGetProperty("snippetSupport", out var snippets)
						&& snippets.ValueKind == JsonValueKind.True;
					Reply(id, new
					{
						capabilities = new
						{
							textDocumentSync = new { openClose = true, change = 1 },
							documentHighlightProvider = true,
							completionProvider = new { triggerCharacters = new[] { "<", " ", "\"", "/", ":", "." } },
							definitionProvider = true,
							hoverProvider = true,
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
						var uri = document.GetProperty("uri").GetString();
						lock (_documents)
							_documents[uri] = document.GetProperty("text").GetString();
						ListenToProjectOf(uri);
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

				case "textDocument/completion":
					Reply(id, Complete(parameters));
					return true;

				case "textDocument/definition":
					Reply(id, Definition(parameters));
					return true;

				case "textDocument/hover":
					Reply(id, Hover(parameters));
					return true;

				default:
					// Requests this server does not offer; notifications are ignored.
					if (hasId && method != null)
						ReplyError(id, -32601, "Unhandled method " + method);
					return true;
			}
		}

		// The UX file and text a request is about, and the language of its project; null for
		// another file, or one in no project.
		(string Text, int Offset, UxLanguage Language) Document(JsonElement parameters)
		{
			var uri = parameters.GetProperty("textDocument").GetProperty("uri").GetString();
			var file = FileOf(uri);
			if (_languages == null || file == null || !file.EndsWith(".ux", StringComparison.OrdinalIgnoreCase))
				return default;

			string text;
			lock (_documents)
				_documents.TryGetValue(uri, out text);
			if (text == null)
				return default;

			var position = parameters.GetProperty("position");
			var offset = OffsetOf(text, position.GetProperty("line").GetInt32(), position.GetProperty("character").GetInt32());
			var language = _languages.For(file, text);
			return language == null ? default : (text, offset, language);
		}

		object Complete(JsonElement parameters)
		{
			var (text, offset, language) = Document(parameters);
			if (language == null)
				return null;

			var context = UxContext.At(text, offset);
			var range = new { start = PositionOf(text, context.PrefixStart), end = PositionOf(text, offset) };
			return new
			{
				isIncomplete = false,
				items = language.Complete(context).Select(item => new
				{
					label = item.Label,
					kind = KindOf(item.Kind),
					detail = item.Detail,
					documentation = item.Doc != null ? new { kind = "markdown", value = item.Doc } : null,
					textEdit = new { range, newText = _snippets ? item.Insert : item.Insert.Replace("${1}", "") },
					insertTextFormat = _snippets ? 2 : 1,
				}).ToArray(),
			};
		}

		static int KindOf(UxCompletionKind kind) =>
			kind == UxCompletionKind.Class ? 7
			: kind == UxCompletionKind.Property ? 10
			: kind == UxCompletionKind.Event ? 23
			: kind == UxCompletionKind.Value ? 20
			: 14;

		object Definition(JsonElement parameters)
		{
			var (text, offset, language) = Document(parameters);
			if (language == null)
				return null;

			var (context, name) = NameAt(text, offset);
			var location = name != null ? language.Definition(context, name) : null;
			if (location == null)
				return null;
			var line = Math.Max(location.Line - 1, 0);
			return new
			{
				uri = new Uri(location.File).AbsoluteUri,
				range = new { start = new { line, character = 0 }, end = new { line, character = 0 } },
			};
		}

		object Hover(JsonElement parameters)
		{
			var (text, offset, language) = Document(parameters);
			if (language == null)
				return null;

			var (context, name) = NameAt(text, offset);
			var description = name != null ? language.Describe(context, name) : null;
			return description == null ? null : new { contents = new { kind = "markdown", value = description } };
		}

		// The tag or attribute name the offset is on, with where it is.
		static (UxContext Context, string Name) NameAt(string text, int offset)
		{
			var start = offset;
			while (start > 0 && UxContext.IsNameChar(text[start - 1]))
				start--;
			var end = offset;
			while (end < text.Length && UxContext.IsNameChar(text[end]))
				end++;
			if (start == end)
				return (null, null);

			var context = UxContext.At(text, end);
			var isName = context.Place == UxPlace.TagName || context.Place == UxPlace.ClosingTag || context.Place == UxPlace.AttributeName;
			return isName && context.PrefixStart == start ? (context, context.Prefix) : (null, null);
		}

		// LSP positions count UTF-16 code units, as .NET strings do.
		static int OffsetOf(string text, int line, int character)
		{
			var offset = 0;
			for (var l = 0; l < line; ++l)
			{
				var next = text.IndexOf('\n', offset);
				if (next < 0)
					return text.Length;
				offset = next + 1;
			}
			var lineEnd = text.IndexOf('\n', offset);
			if (lineEnd < 0)
				lineEnd = text.Length;
			return Math.Min(offset + character, lineEnd);
		}

		static object PositionOf(string text, int offset)
		{
			var line = 0;
			var lineStart = 0;
			for (var i = 0; i < offset && i < text.Length; ++i)
				if (text[i] == '\n')
				{
					line++;
					lineStart = i + 1;
				}
			return new { line, character = offset - lineStart };
		}

		// Starts listening to the preview of the project of a UX file, once per project.
		void ListenToProjectOf(string uri)
		{
			var file = FileOf(uri);
			if (_listen == null || _projectOf == null || file == null || !file.EndsWith(".ux", StringComparison.OrdinalIgnoreCase))
				return;

			var project = _projectOf(file);
			if (project == null)
				return;

			lock (_listening)
			{
				if (_listening.ContainsKey(project))
					return;
				_listening[project] = _listen(project, message => OnPreviewEvent(project, message));
			}
		}

		void OnPreviewEvent(string project, IBinaryMessage message)
		{
			var issues = message.TryParse(ProjectIssues.MessageType, ProjectIssues.ReadDataFrom);
			if (issues.HasValue)
			{
				PublishDiagnostics(project, issues.Value.Issues);
				return;
			}

			var shown = message.TryParse(SourceShown.MessageType, SourceShown.ReadDataFrom);
			if (shown.HasValue)
				ShowDocument(shown.Value);
		}

		// The project's problems in place of those published before; files that have none now
		// are published empty, which clears them.
		void PublishDiagnostics(string project, IReadOnlyList<ProjectIssue> issues)
		{
			lock (_published)
			{
				var uris = new List<string>();
				foreach (var file in issues.GroupBy(i => i.File))
				{
					var lines = ReadLines(file.Key);
					var uri = new Uri(file.Key).AbsoluteUri;
					uris.Add(uri);
					Notify("textDocument/publishDiagnostics", new
					{
						uri,
						diagnostics = file.Select(issue => new
						{
							range = RangeOf(issue, lines),
							severity = issue.IsError ? 1 : 2,
							source = "fuse-preview",
							message = issue.Message.Trim(),
						}).ToArray(),
					});
				}

				if (_published.TryGetValue(project, out var before))
					foreach (var uri in before.Except(uris))
						Notify("textDocument/publishDiagnostics", new { uri, diagnostics = Array.Empty<object>() });
				_published[project] = uris;
			}
		}

		// From the column to the end of the line, or the line's text without a column. The UX
		// compiler gives every problem column 1, which is taken as no column.
		static object RangeOf(ProjectIssue issue, string[] lines)
		{
			var line = issue.Line - 1;
			var length = line < lines.Length ? lines[line].Length : 0;
			var start = issue.Column > 1 ? Math.Min(issue.Column - 1, length) : 0;
			if (issue.Column <= 1 && line < lines.Length)
				start = lines[line].Length - lines[line].TrimStart().Length;
			return new
			{
				start = new { line, character = start },
				end = new { line, character = Math.Max(length, start) },
			};
		}

		static string[] ReadLines(string file)
		{
			try
			{
				return File.ReadAllLines(file);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				return new string[0];
			}
		}

		// Editors that cannot open a document for the server are told where it is instead.
		void ShowDocument(SourceShown shown)
		{
			var uri = new Uri(shown.File).AbsoluteUri;
			var line = Math.Max(shown.Line - 1, 0);
			if (_canShowDocument)
			{
				Request("window/showDocument", new
				{
					uri,
					takeFocus = true,
					selection = new { start = new { line, character = 0 }, end = new { line, character = 0 } },
				});
			}
			else
			{
				Notify("window/showMessage", new
				{
					type = 3,
					message = "Tapped " + (string.IsNullOrEmpty(shown.Name) ? "" : shown.Name + " at ") + shown.File + ":" + shown.Line,
				});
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

		void Notify(string method, object parameters) =>
			Write(new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["method"] = method, ["params"] = parameters });

		// The editor's answer is not waited for; it comes in as a message without a method.
		void Request(string method, object parameters) =>
			Write(new Dictionary<string, object>
			{
				["jsonrpc"] = "2.0",
				["id"] = "fuse-preview-" + Interlocked.Increment(ref _requestId),
				["method"] = method,
				["params"] = parameters,
			});

		void Reply(JsonElement id, object result) =>
			Write(new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result });

		void ReplyError(JsonElement id, int code, string message) =>
			Write(new Dictionary<string, object> { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new { code, message } });

		// Optional fields left unset are left out; a reply's null result is kept, as it is a
		// dictionary entry.
		static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
		{
			DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
		};

				void Write(object message)
		{
			var body = JsonSerializer.SerializeToUtf8Bytes(message, JsonOptions);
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

	// Listens to the preview of a project: connects, subscribes, and passes on what it sends,
	// connecting again whenever the preview is not running or stops, until disposed.
	sealed class PreviewListener : IDisposable
	{
		static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

		readonly string _project;
		readonly Action<IBinaryMessage> _onEvent;
		readonly ManualResetEventSlim _stopped = new ManualResetEventSlim();
		readonly object _lock = new object();
		PreviewControlClient _client;

		public PreviewListener(string project, Action<IBinaryMessage> onEvent)
		{
			_project = project;
			_onEvent = onEvent;
			new Thread(Listen) { IsBackground = true, Name = "Preview events" }.Start();
		}

		void Listen()
		{
			while (!_stopped.IsSet)
			{
				var connected = false;
				try
				{
					var client = PreviewControlClient.Connect(_project, TimeSpan.FromSeconds(2));
					lock (_lock)
					{
						if (_stopped.IsSet)
						{
							client.Dispose();
							return;
						}
						_client = client;
					}

					client.Subscribe();
					connected = true;
					while (true)
						_onEvent(client.ReadEvent());
				}
				catch (Exception e) when (e is PreviewControlException || e is ObjectDisposedException)
				{
				}
				finally
				{
					lock (_lock)
					{
						_client?.Dispose();
						_client = null;
					}
				}

				// The problems were the stopped preview's.
				if (connected && !_stopped.IsSet)
					_onEvent(new ProjectIssues(new ProjectIssue[0]));
				_stopped.Wait(RetryDelay);
			}
		}

		public void Dispose()
		{
			lock (_lock)
			{
				_stopped.Set();
				_client?.Dispose();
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
