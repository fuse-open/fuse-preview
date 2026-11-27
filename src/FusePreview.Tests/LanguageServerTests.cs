using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using FusePreview.Cli;
using Xunit;

namespace FusePreview.Tests
{
	public class LanguageServerTests
	{
		sealed class Recorder : IElementHighlighter
		{
			public readonly List<(string File, int Line, string Text)> Calls = new List<(string, int, string)>();

			public void Highlight(string file, int line, string text)
			{
				lock (Calls)
					Calls.Add((file, line, text));
			}
		}

		static byte[] Frame(object message)
		{
			var body = JsonSerializer.SerializeToUtf8Bytes(message);
			var header = Encoding.ASCII.GetBytes("Content-Length: " + body.Length + "\r\n\r\n");
			var all = new byte[header.Length + body.Length];
			header.CopyTo(all, 0);
			body.CopyTo(all, header.Length);
			return all;
		}

		static List<JsonElement> Replies(byte[] output)
		{
			var replies = new List<JsonElement>();
			var text = Encoding.UTF8.GetString(output);
			var at = 0;
			while (at < text.Length)
			{
				var end = text.IndexOf("\r\n\r\n", at);
				var length = int.Parse(text.Substring(at, end - at).Split(':')[1].Trim());
				replies.Add(JsonDocument.Parse(text.Substring(end + 4, length)).RootElement.Clone());
				at = end + 4 + length;
			}
			return replies;
		}

		static (int Exit, List<JsonElement> Replies) Serve(Recorder recorder, params object[] messages)
		{
			var input = new MemoryStream();
			foreach (var message in messages)
				input.Write(Frame(message));
			input.Position = 0;
			var output = new MemoryStream();
			var exit = new LanguageServer(input, output, recorder).Serve();
			return (exit, Replies(output.ToArray()));
		}

		static readonly string Uri = new System.Uri(Path.Combine(Path.GetTempPath(), "App", "MainView.ux")).AbsoluteUri;

		[Fact]
		public void TheCursorOfAUxFileIsHighlighted()
		{
			var recorder = new Recorder();
			var (exit, replies) = Serve(recorder,
				new { jsonrpc = "2.0", id = 1, method = "initialize", @params = new { } },
				new { jsonrpc = "2.0", method = "initialized", @params = new { } },
				new { jsonrpc = "2.0", method = "textDocument/didOpen", @params = new { textDocument = new { uri = Uri, languageId = "xml", version = 1, text = "<App>\n</App>\n" } } },
				new { jsonrpc = "2.0", method = "textDocument/didChange", @params = new { textDocument = new { uri = Uri, version = 2 }, contentChanges = new[] { new { text = "<App>\n\t<Text />\n</App>\n" } } } },
				new { jsonrpc = "2.0", id = 2, method = "textDocument/documentHighlight", @params = new { textDocument = new { uri = Uri }, position = new { line = 1, character = 3 } } },
				new { jsonrpc = "2.0", id = "three", method = "shutdown" },
				new { jsonrpc = "2.0", method = "exit" });

			Assert.Equal(0, exit);
			Assert.Equal(3, replies.Count);
			Assert.True(replies[0].GetProperty("result").GetProperty("capabilities").GetProperty("documentHighlightProvider").GetBoolean());
			Assert.Equal(2, replies[1].GetProperty("id").GetInt32());
			var name = Assert.Single(replies[1].GetProperty("result").EnumerateArray());
			Assert.Equal(2, name.GetProperty("range").GetProperty("start").GetProperty("character").GetInt32());
			Assert.Equal(6, name.GetProperty("range").GetProperty("end").GetProperty("character").GetInt32());
			Assert.Equal("three", replies[2].GetProperty("id").GetString());

			var call = Assert.Single(recorder.Calls);
			Assert.Equal(new System.Uri(Uri).LocalPath, call.File);
			Assert.Equal(2, call.Line);
			Assert.Equal("<App>\n\t<Text />\n</App>\n", call.Text);
		}

		[Fact]
		public void OtherFilesAndUnknownRequestsAreLeftAlone()
		{
			var recorder = new Recorder();
			var other = Uri.Replace("MainView.ux", "App.unoproj");
			var (exit, replies) = Serve(recorder,
				new { jsonrpc = "2.0", method = "textDocument/didOpen", @params = new { textDocument = new { uri = other, languageId = "json", version = 1, text = "{}" } } },
				new { jsonrpc = "2.0", id = 1, method = "textDocument/documentHighlight", @params = new { textDocument = new { uri = other }, position = new { line = 0, character = 0 } } },
				new { jsonrpc = "2.0", id = 2, method = "textDocument/hover", @params = new { } });

			// Without shutdown, stopping at the end of the input is an error exit.
			Assert.Equal(1, exit);
			Assert.Equal(-32601, replies[1].GetProperty("error").GetProperty("code").GetInt32());
			Assert.Empty(recorder.Calls);
		}
	}
}
