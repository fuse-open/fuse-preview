using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Threading;
using Fuse.Preview;
using FusePreview.Cli;
using Outracks;
using Outracks.Simulator.Protocol;
using Xunit;

namespace FusePreview.Tests
{
	// 'fuse-preview mcp': the protocol, and what each tool asks the preview, against a host that
	// answers as the real one does.
	// PreviewLog prints to the console, which AppOutputTests capture.
	[Collection("Console")]
	public class McpServerTests : IDisposable
	{
		readonly string _dir = TempDir.Create();
		readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
		readonly List<IBinaryMessage> _received = new List<IBinaryMessage>();
		readonly McpServer _server;
		// What the host's log has printed, numbered from 1.
		readonly List<string> _log = new List<string> { "line 1", "line 2", "line 3", "line 4", "line 5" };

		string Project => Path.Combine(_dir, "App.unoproj");

		public McpServerTests()
		{
			File.WriteAllText(Project, "{}");
			_listener.Start();
			PreviewConnection.TokenFor(Project);
			File.WriteAllText(PreviewConnection.HostFileFor(Project), ((IPEndPoint)_listener.LocalEndpoint).Port.ToString());
			new Thread(Host) { IsBackground = true }.Start();
			_server = new McpServer(TextReader.Null, TextWriter.Null, Project, "1.2.3");
		}

		public void Dispose()
		{
			_listener.Stop();
			Directory.Delete(_dir, true);
		}

		// Answers each connection's messages: app questions by kind, the log, and subscriptions.
		void Host()
		{
			try
			{
				while (true)
				{
					var client = _listener.AcceptTcpClient();
					new Thread(() => Serve(client)) { IsBackground = true }.Start();
				}
			}
			catch (SocketException) { }
			catch (ObjectDisposedException) { }
			// The test ended, and stopped the listener, before this thread first waited on it.
			catch (InvalidOperationException) { }
		}

		void Serve(TcpClient client)
		{
			using (client)
			using (var stream = client.GetStream())
			using (var reader = new BinaryReader(stream))
			using (var writer = new BinaryWriter(stream))
			{
				try
				{
					BinaryMessage.ReadFrom(reader, maxLength: 4096);
					Reply(writer, new DebugLog("host", "host", "connected"));
					while (true)
					{
						var message = BinaryMessage.ReadFrom(reader);
						lock (_received)
							_received.Add(message);

						var command = message.TryParse(PreviewCommand.MessageType, PreviewCommand.ReadDataFrom);
						if (command.HasValue && command.Value.Name == PreviewCommand.Subscribe)
						{
							Reply(writer, new DebugLog("host", "host", "subscribed"));
							Reply(writer, new ProjectIssues(new[] { new ProjectIssue(Path.Combine(_dir, "MainView.ux"), 3, 5, true, "Unknown tag") }));
							continue;
						}

						var query = message.TryParse(AppQuery.MessageType, AppQuery.ReadDataFrom);
						if (!query.HasValue)
						{
							Reply(writer, new DebugLog("host", "host", "did " + (command.HasValue ? command.Value.Name : message.Type)));
							continue;
						}

						var q = query.Value;
						if (q.Kind == AppQuery.Log)
							Reply(writer, new DebugLog("host", "host", SimulatorServerLog(q.Argument)));
						else if (q.Kind == AppQuery.Set)
							Reply(writer, new DebugLog("host", "host", new JsonObject { ["path"] = "1/0/0", ["type"] = "Text", ["file"] = "MainView.ux", ["line"] = 4,
								["x"] = 20, ["y"] = 82, ["w"] = 362, ["h"] = 28.7, ["properties"] = new JsonArray(new JsonArray("FontSize", "20")) }.ToJsonString()));
						else if (q.Kind == AppQuery.Network && q.Argument.StartsWith("id="))
							Reply(writer, new DebugLog("host", "host", q.Argument == "id=1/2"
								? "{\"app\":1,\"id\":\"2\",\"responseBody\":\"[]\"}"
								: "{\"error\":\"No request " + q.Argument.Substring(3) + " is kept\"}"));
						else if (q.Kind == AppQuery.Network)
							Reply(writer, new DebugLog("host", "host", NetworkJson));
						else if (q.Kind == AppQuery.Tap && q.Argument == "9/9")
							Reply(writer, PreviewControl.Failed("There is no element at 9/9"));
						else if (q.Kind == AppQuery.Inspect)
							Reply(writer, new DebugLog("host", "host", new JsonObject { ["path"] = "0", ["type"] = "Text", ["asked"] = q.Argument }.ToJsonString()));
						else if (q.Kind == AppQuery.Tree && q.Argument == "actionable")
							Reply(writer, new DebugLog("host", "host", ScreenJson));
						else if (q.Kind == AppQuery.Screenshot)
							Reply(writer, new DebugLog("host", "host", Convert.ToBase64String(ScreenshotMarks.Encode(40, 30, new byte[40 * 30 * 4]))));
						else if (q.Kind == AppQuery.Tree)
							Reply(writer, new DebugLog("host", "host", "{\"path\":\"\",\"type\":\"App\",\"children\":[]}"));
						else
							Reply(writer, new DebugLog("host", "host", q.Kind + "(" + q.Argument + ")"));
					}
				}
				catch (EndOfStreamException) { }
				catch (IOException) { }
			}
		}

		// A button, a text and a list, as the app lists what is on screen.
		const string ScreenJson = "{\"w\":40,\"h\":30,\"items\":["
			+ "{\"path\":\"1/0/0\",\"does\":\"text\",\"type\":\"Text\",\"label\":\"Count: 0\",\"file\":\"MainView.ux\",\"line\":4,\"x\":0,\"y\":0,\"w\":40,\"h\":5},"
			+ "{\"path\":\"1/0/1\",\"does\":\"tap\",\"type\":\"Panel\",\"name\":\"addOne\",\"label\":\"Add one\",\"file\":\"MainView.ux\",\"line\":5,\"x\":2,\"y\":6,\"w\":20,\"h\":10},"
			+ "{\"path\":\"1/0/2\",\"does\":\"scroll\",\"type\":\"ScrollView\",\"x\":0,\"y\":18,\"w\":40,\"h\":12}"
			+ "],\"hidden\":7}";

		// The log's lines from first on, as the host's log answers.
		string SimulatorServerLog(string first)
		{
			long.TryParse(first, out var from);
			var lines = new JsonArray();
			lock (_log)
			{
				for (var n = Math.Max(1, from); n <= _log.Count; n++)
					lines.Add(_log[(int)n - 1]);
				return new JsonObject { ["next"] = _log.Count + 1, ["lines"] = lines }.ToJsonString();
			}
		}

		void Print(params string[] lines)
		{
			lock (_log)
				_log.AddRange(lines);
		}

		// A request, a failed one and a WebSocket, as the host lists them; uno lacks its hook.
		const string NetworkJson = "{\"change\":9,\"missing\":[{\"shows\":\"HTTP requests\",\"needs\":\"a uno with Uno.Net.Http.HttpObserver\"}],\"requests\":["
			+ "{\"app\":1,\"id\":\"2\",\"method\":\"GET\",\"url\":\"https://api.test/items\",\"status\":200,\"statusText\":\"OK\",\"duration\":134,\"size\":2150},"
			+ "{\"app\":1,\"id\":\"3\",\"method\":\"POST\",\"url\":\"https://api.test/save\",\"failed\":true,\"statusText\":\"timed out\"},"
			+ "{\"app\":1,\"id\":\"4\",\"kind\":\"websocket\",\"method\":\"GET\",\"url\":\"wss://api.test/live\",\"status\":101,\"messages\":14,\"size\":800}"
			+ "]}";

		static void Reply(BinaryWriter writer, IBinaryMessage message)
		{
			message.WriteTo(writer);
			writer.Flush();
		}

		JsonObject Call(string tool, JsonObject args = null)
		{
			var request = new JsonObject
			{
				["jsonrpc"] = "2.0",
				["id"] = 7,
				["method"] = "tools/call",
				["params"] = new JsonObject { ["name"] = tool, ["arguments"] = args ?? new JsonObject() },
			};
			var reply = _server.Handle(request.ToJsonString());
			Assert.Equal(7, (int)reply["id"]);
			return reply["result"].AsObject();
		}

		static string TextOf(JsonObject result) => (string)result["content"][0]["text"];

		// The last question a tool asked; not where the log ends, which every call asks after it.
		AppQuery LastQuery()
		{
			lock (_received)
				return _received.Select(m => m.TryParse(AppQuery.MessageType, AppQuery.ReadDataFrom))
					.Where(q => q.HasValue && q.Value.Kind != AppQuery.Log).Select(q => q.Value).Last();
		}

		[Fact]
		public void InitializeSaysWhatItIs()
		{
			var reply = _server.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"2025-03-26\"}}");
			var result = reply["result"];
			Assert.Equal("2025-03-26", (string)result["protocolVersion"]);
			Assert.Equal("fuse-preview", (string)result["serverInfo"]["name"]);
			Assert.Equal("1.2.3", (string)result["serverInfo"]["version"]);
			Assert.NotNull(result["capabilities"]["tools"]);
		}

		[Fact]
		public void AnUnknownProtocolGetsTheLatest()
		{
			var reply = _server.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"initialize\",\"params\":{\"protocolVersion\":\"1999-01-01\"}}");
			Assert.Equal("2025-06-18", (string)reply["result"]["protocolVersion"]);
		}

		[Fact]
		public void NotificationsGetNoAnswer()
		{
			Assert.Null(_server.Handle("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"));
		}

		[Fact]
		public void BadMessagesGetErrors()
		{
			Assert.Equal(-32700, (int)_server.Handle("{not json")["error"]["code"]);
			Assert.Equal(-32601, (int)_server.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"nope\"}")["error"]["code"]);
			Assert.Equal(-32602, (int)_server.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"nope\"}}")["error"]["code"]);
		}

		[Fact]
		public void EveryToolHasASchema()
		{
			var tools = _server.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}")["result"]["tools"].AsArray();
			var names = tools.Select(t => (string)t["name"]).ToList();
			Assert.Contains("screenshot", names);
			Assert.Contains("tap", names);
			Assert.Contains("type_text", names);
			Assert.Contains("get_log", names);
			Assert.Contains("swipe", names);
			Assert.Contains("scroll", names);
			foreach (var tool in tools)
			{
				Assert.Equal("object", (string)tool["inputSchema"]["type"]);
				Assert.False(string.IsNullOrEmpty((string)tool["description"]));
			}
		}

		[Fact]
		public void AScreenshotIsAnImage()
		{
			var result = Call("screenshot");
			Assert.False((bool)result["isError"]);
			Assert.Equal("image", (string)result["content"][0]["type"]);
			Assert.Equal("image/png", (string)result["content"][0]["mimeType"]);
			Assert.NotNull(ScreenshotMarks.Decode(Convert.FromBase64String((string)result["content"][0]["data"]), out var w, out var h));
			Assert.Equal((40, 30), (w, h));
		}

		[Fact]
		public void TapsGoToAnElementOrAPoint()
		{
			Assert.Equal("tap(0/2/1)", TextOf(Call("tap", new JsonObject { ["target"] = "/0/2/1/" })));
			Assert.Equal("tap(Pages/Home.ux:12)", TextOf(Call("tap", new JsonObject { ["target"] = "./Pages\\Home.ux:12" })));
			Assert.Equal("tap(120.5,340)", TextOf(Call("tap", new JsonObject { ["x"] = 120.5, ["y"] = 340 })));

			var missing = Call("tap");
			Assert.True((bool)missing["isError"]);
			Assert.Contains("needs a label or a target, or x and y", TextOf(missing));
		}

		[Fact]
		public void ElementsAreNamedByWhatTheyShowOrTheirName()
		{
			Assert.Equal("tap(\"Sign in\")", TextOf(Call("tap", new JsonObject { ["label"] = " Sign in " })));
			Assert.Equal("tap(#submit)", TextOf(Call("tap", new JsonObject { ["target"] = "#submit" })));
			Call("inspect_element", new JsonObject { ["label"] = "Email" });
			Assert.Equal(AppQuery.Inspect, LastQuery().Kind);
			Assert.Equal("\"Email\"", LastQuery().Argument);

			Call("type_text", new JsonObject { ["label"] = "Email", ["text"] = "a@b.c" });
			Assert.Equal("\"Email\"\na@b.c", LastQuery().Argument);
		}

		[Fact]
		public void ALongPressHoldsTheFingerDown()
		{
			Assert.Equal("tap(#menu\nhold=0.8)", TextOf(Call("tap", new JsonObject { ["target"] = "#menu", ["hold_seconds"] = 0.8 })));
		}

		[Fact]
		public void SwipesGoAWayFromWhereTheyStart()
		{
			Assert.Equal("swipe(\ndirection=left)", TextOf(Call("swipe", new JsonObject { ["direction"] = "left" })));
			Assert.Equal("swipe(10,20\ndirection=up\ndistance=300\nseconds=0.1)",
				TextOf(Call("swipe", new JsonObject { ["x"] = 10, ["y"] = 20, ["direction"] = "up", ["distance"] = 300, ["seconds"] = 0.1 })));
			Assert.True((bool)Call("swipe", new JsonObject { ["x"] = 10, ["y"] = 20 })["isError"]);
		}

		[Fact]
		public void ScrollingGoesAWayOrToAnElement()
		{
			Assert.Equal("scroll(\ndirection=down)", TextOf(Call("scroll", new JsonObject { ["direction"] = "down" })));
			Assert.Equal("scroll(#list\ndirection=up\namount=120)",
				TextOf(Call("scroll", new JsonObject { ["target"] = "#list", ["direction"] = "up", ["amount"] = 120 })));
			Assert.Equal("scroll(\"Terms\")", TextOf(Call("scroll", new JsonObject { ["label"] = "Terms" })));
			Assert.True((bool)Call("scroll")["isError"]);
		}

		[Fact]
		public void WhatTheAppCannotDoIsAnErrorResult()
		{
			var result = Call("tap", new JsonObject { ["target"] = "9/9" });
			Assert.True((bool)result["isError"]);
			Assert.Equal("There is no element at 9/9", TextOf(result));
		}

		[Fact]
		public void TypingSendsTheInputThenTheText()
		{
			Call("type_text", new JsonObject { ["target"] = "MainView.ux:7", ["text"] = "hello\nworld" });
			var query = LastQuery();
			Assert.Equal(AppQuery.TypeText, query.Kind);
			Assert.Equal("MainView.ux:7\nhello\nworld", query.Argument);
		}

		[Fact]
		public void TheLogGoesOnFromWhereItLeftOff()
		{
			var all = TextOf(Call("get_log", new JsonObject { ["since"] = 0 }));
			Assert.StartsWith("line 1\n", all);
			Assert.EndsWith("line 5\n[next: 6]", all);

			// After the last line, nothing more until the preview prints again.
			Assert.Equal("(nothing new)\n[next: 6]", TextOf(Call("get_log")));
			Assert.StartsWith("line 4\n", TextOf(Call("get_log", new JsonObject { ["since"] = 4 })));
		}

		[Fact]
		public void TheLogLeavesOutBuildNoise()
		{
			Assert.True(McpServer.IsBuildNoise("Building 12/90: Fuse.Nodes  0,11 s"));
			Assert.True(McpServer.IsBuildNoise("/app/build/src/Fuse.g.mm:921:71: warning: 'statusBarOrientation' is deprecated"));
			Assert.True(McpServer.IsBuildNoise("ld: warning: ignoring duplicate libraries: '-lobjc'"));
			Assert.False(McpServer.IsBuildNoise("App: clicked 1"));
			Assert.False(McpServer.IsBuildNoise("MainView.ux:20: error: Data type not found: Bogus"));
			Assert.False(McpServer.IsBuildNoise("Building ios-sim app (preview)"));
		}

		[Fact]
		public void TheTreeListsWhatCanBeActedOnNumbered()
		{
			var text = TextOf(Call("get_element_tree"));
			Assert.Contains("Screen 40×30 points.", text);
			Assert.Contains("     text    Text \"Count: 0\"  at 0,0 40×5  MainView.ux:4  (1/0/0)", text);
			Assert.Contains("[1]  tap     Panel #addOne \"Add one\"  at 2,6 20×10  MainView.ux:5  (1/0/1)", text);
			Assert.Contains("[2]  scroll  ScrollView  at 0,18 40×12  (1/0/2)", text);
			Assert.Contains("7 more scrolled out of view", text);
			Assert.Equal(AppQuery.Tree, LastQuery().Kind);
			Assert.Equal("actionable", LastQuery().Argument);

			// The full tree is still there.
			Call("get_element_tree", new JsonObject { ["full"] = true });
			Assert.Equal("", LastQuery().Argument);
		}

		[Fact]
		public void IconsAreNamedByTheirCodePoints()
		{
			Assert.Equal("icon U+EDFC", McpServer.Label("\uEDFC"));
			Assert.Equal("icon U+E8B6 U+F0001", McpServer.Label(" \uE8B6 \U000F0001"));
			Assert.Equal("\"Presensi\"", McpServer.Label("Presensi"));
			Assert.Equal("\"\\uEDFC Presensi\"", McpServer.Label("\uEDFC Presensi"));
			Assert.Equal("\"\"", McpServer.Label(""));
		}

		[Fact]
		public void MarksNameWhatTheTreeNumbered()
		{
			var before = Call("tap", new JsonObject { ["mark"] = 1 });
			Assert.True((bool)before["isError"]);
			Assert.Contains("get_element_tree or screenshot with marks", TextOf(before));

			Call("get_element_tree");
			Assert.Equal("tap(1/0/1)", TextOf(Call("tap", new JsonObject { ["mark"] = 1 })));
			Assert.Equal("scroll(1/0/2\ndirection=down)", TextOf(Call("scroll", new JsonObject { ["mark"] = 2, ["direction"] = "down" })));
			Assert.Contains("from 1 to 2", TextOf(Call("tap", new JsonObject { ["mark"] = 9 })));
		}

		[Fact]
		public void AMarkedScreenshotHasBoxesAndTheirList()
		{
			var result = Call("screenshot", new JsonObject { ["marks"] = true });
			Assert.False((bool)result["isError"]);
			var png = Convert.FromBase64String((string)result["content"][0]["data"]);
			var pixels = ScreenshotMarks.Decode(png, out var width, out _);

			// Mark 1's box starts at 2,6 in its colour; the screen around it is still black.
			var at = (6 * width + 2) * 4;
			Assert.Equal(new byte[] { 233, 30, 99, 255 }, pixels.Skip(at).Take(4));
			Assert.Equal(new byte[] { 0, 0, 0, 0 }, pixels.Skip((1 * width + 30) * 4).Take(4));
			Assert.Contains("[1]  tap", (string)result["content"][1]["text"]);
		}

		[Fact]
		public void ScreenshotsSurviveBeingReadAndWritten()
		{
			var rgba = new byte[3 * 2 * 4];
			for (var i = 0; i < rgba.Length; i++)
				rgba[i] = (byte)(i * 11);
			var back = ScreenshotMarks.Decode(ScreenshotMarks.Encode(3, 2, rgba), out var w, out var h);
			Assert.Equal((3, 2), (w, h));
			Assert.Equal(rgba, back);
		}

		[Fact]
		public void SixteenBitScreenshotsKeepTheHighByte()
		{
			// iOS renders wide-colour screens 16 bits a channel: 2×1, red then a half grey.
			var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAABEAYAAACksqPJAAAAGUlEQVR4nGP4L8RgwhD2/38DYwNTA3M9AwA0agWfRS7/JwAAAABJRU5ErkJggg==");
			var pixels = ScreenshotMarks.Decode(png, out var w, out var h);
			Assert.Equal((2, 1), (w, h));
			Assert.Equal(new byte[] { 0xff, 0x00, 0x00, 0xff, 0x80, 0x80, 0x80, 0x7f }, pixels);
		}

		[Fact]
		public void WaitingIsForAnElementOrForTheAppToSettle()
		{
			Assert.Equal("wait(\"Done\"\nseconds=5)", TextOf(Call("wait", new JsonObject { ["label"] = "Done" })));
			Assert.Equal("wait(#spinner\ngone=true\nseconds=12)",
				TextOf(Call("wait", new JsonObject { ["target"] = "#spinner", ["gone"] = true, ["seconds"] = 60 })));
			Assert.Equal("wait(\nseconds=2)", TextOf(Call("wait", new JsonObject { ["seconds"] = 2 })));
		}

		[Fact]
		public void ProblemsAreListedByFileAndLine()
		{
			Assert.Equal("MainView.ux:3:5: error: Unknown tag", TextOf(Call("get_problems")));
		}

		[Fact]
		public void DebugAidsAreTurnedOnAndOff()
		{
			Assert.Equal("did network-on", TextOf(Call("set_debug_aid", new JsonObject { ["aid"] = "network", ["on"] = true })));
			Assert.True((bool)Call("set_debug_aid", new JsonObject { ["aid"] = "lasers", ["on"] = true })["isError"]);
		}

		[Fact]
		public void WithoutAPreviewToolsSayToStartOne()
		{
			File.Delete(PreviewConnection.HostFileFor(Project));
			var server = new McpServer(TextReader.Null, TextWriter.Null, Project, "1.2.3");
			var result = server.Handle("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/call\",\"params\":{\"name\":\"screenshot\"}}")["result"];
			Assert.True((bool)result["isError"]);
			Assert.Contains("No preview is running", (string)result["content"][0]["text"]);
		}

		[Fact]
		public void ReloadsAreReadFromTheLog()
		{
			Assert.Equal(McpServer.Reload.Updated, McpServer.ReloadOf("Preview updated"));
			Assert.Equal(McpServer.Reload.Failed, McpServer.ReloadOf("The UX did not compile:"));
			Assert.Equal(McpServer.Reload.Failed, McpServer.ReloadOf("The app did not build, so the apps keep running the previous build."));
			Assert.Equal(McpServer.Reload.Rebuilding, McpServer.ReloadOf("MainView.uno changed, rebuilding the app"));
			Assert.Equal(McpServer.Reload.None, McpServer.ReloadOf("App: hello"));
		}

		[Fact]
		public void WaitingForAReloadReadsTheLogSinceTheLastCall()
		{
			Call("get_stats");
			Print("MainView.ux changed", "App: Error: x is not defined", "Preview updated");
			var reloaded = Call("wait_for_reload", new JsonObject { ["seconds"] = 2 });
			Assert.False((bool)reloaded["isError"]);
			Assert.Equal("Reloaded and settled.\nThe app logged meanwhile:\nApp: Error: x is not defined", TextOf(reloaded));
			Assert.Equal("wait(\nseconds=3)", LastQuery().Kind + "(" + LastQuery().Argument + ")");

			Print("The UX did not compile:", "  MainView.ux:3: error: Unknown tag 'Txt'");
			var failed = Call("wait_for_reload", new JsonObject { ["seconds"] = 2 });
			Assert.True((bool)failed["isError"]);
			Assert.Equal("The UX did not compile:\n  MainView.ux:3: error: Unknown tag 'Txt'", TextOf(failed));

			var nothing = Call("wait_for_reload", new JsonObject { ["seconds"] = 0.3 });
			Assert.True((bool)nothing["isError"]);
			Assert.StartsWith("No reload in 0 s", TextOf(nothing));
		}

		[Fact]
		public void APropertyIsSetOnAnElementUntilTheAppReloads()
		{
			var result = Call("set_property", new JsonObject { ["label"] = "Count", ["name"] = "FontSize", ["value"] = "20" });
			Assert.False((bool)result["isError"]);
			Assert.Equal("FontSize of Text (MainView.ux:4) is now 20 in the app, until it reloads; it is 362×28.7 at 20,82."
				+ " To keep it, write FontSize=\"...\" on the tag at MainView.ux:4.", TextOf(result));
			Assert.Equal("\"Count\"\nFontSize\n20", LastQuery().Argument);
		}

		[Fact]
		public void TheNetworkIsListedThenOneRequestInFull()
		{
			var list = TextOf(Call("get_network"));
			Assert.Equal("Not shown: HTTP requests, which needs a uno with Uno.Net.Http.HttpObserver.\n"
				+ "[1/2] GET 200 OK  134 ms  2.1 KB  https://api.test/items\n"
				+ "[1/3] POST failed (timed out)  https://api.test/save\n"
				+ "[1/4] WebSocket open  14 messages  800 B  wss://api.test/live", list);
			Assert.Equal("since=0", LastQuery().Argument);
			Call("get_network");
			Assert.Equal("since=9", LastQuery().Argument);
			Assert.Equal("(no requests yet; they are recorded from now on)", McpServer.NetworkText(JsonNode.Parse("{\"requests\":[]}"), true));
			Assert.Equal("(no new requests)", McpServer.NetworkText(JsonNode.Parse("{\"requests\":[]}"), false));

			Assert.Equal("{\"app\":1,\"id\":\"2\",\"responseBody\":\"[]\"}", TextOf(Call("get_network", new JsonObject { ["id"] = "1/2" })));
			Assert.True((bool)Call("get_network", new JsonObject { ["id"] = "1/99" })["isError"]);
		}

		[Fact]
		public void TheHostLogAnswersFromTheLinesItKept()
		{
			// Other tests print meanwhile, so the lines are found by their number, not by being last;
			// one message keeps its two lines together.
			var a = "mcp test line A " + Guid.NewGuid();
			var b = "mcp test line B " + Guid.NewGuid();
			PreviewLog.Info(a + "\n" + b);
			var everything = JsonNode.Parse(SimulatorServer.LogSince("0"));
			var next = (long)everything["next"];
			var lines = everything["lines"].AsArray().Select(l => (string)l).ToList();
			var index = lines.IndexOf(a);
			Assert.True(index >= 0);
			Assert.Equal(b, lines[index + 1]);

			var numberOfA = next - (lines.Count - index);
			var fromA = JsonNode.Parse(SimulatorServer.LogSince(numberOfA.ToString()))["lines"].AsArray().Select(l => (string)l).ToList();
			Assert.Equal(new[] { a, b }, fromA.Take(2));
			Assert.Empty(JsonNode.Parse(SimulatorServer.LogSince(long.MaxValue.ToString()))["lines"].AsArray());
		}
	}
}
