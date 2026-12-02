using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fuse.Preview;
using Outracks;
using Outracks.Simulator.Protocol;

namespace FusePreview.Cli
{
	// 'fuse-preview mcp': a Model Context Protocol server over stdin and stdout, so an AI agent
	// can see and drive the app a preview runs (Tools). It reaches the preview as the other
	// control commands do (PreviewControlClient), connecting on the first tool call and again
	// when the preview was restarted, so it can start before the preview does.
	sealed class McpServer
	{
		const string LatestProtocol = "2025-06-18";
		static readonly string[] Protocols = { LatestProtocol, "2025-03-26", "2024-11-05" };

		// Lines of the log the first get_log shows when it is not told where to start.
		const int FirstLogLines = 200;

		readonly TextReader _input;
		readonly TextWriter _output;
		readonly string _project;
		readonly Func<string, PreviewControlClient> _connect;
		readonly string _version;
		PreviewControlClient _client;
		long? _nextLogLine;

		// The elements numbered by the last get_element_tree or marked screenshot, by number,
		// as paths: what a tool's mark names.
		readonly Dictionary<int, string> _marks = new Dictionary<int, string>();

		public McpServer(TextReader input, TextWriter output, string project, string version,
			Func<string, PreviewControlClient> connect = null)
		{
			_input = input;
			_output = output;
			_project = project;
			_version = version;
			_connect = connect ?? (p => PreviewControlClient.Connect(p));
		}

		public static int Run(string[] args, string version)
		{
			var project = ProjectLocator.Find(args.Length > 1 ? args[1] : null, Directory.GetCurrentDirectory(), out var error);
			if (project == null)
			{
				Console.Error.WriteLine(error);
				return 1;
			}

			// Messages are UTF-8, one a line; stdout carries nothing else.
			var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
			var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
			new McpServer(input, output, project, version).Serve();
			return 0;
		}

		public void Serve()
		{
			try
			{
				string line;
				while ((line = _input.ReadLine()) != null)
				{
					if (line.Trim().Length == 0)
						continue;
					var reply = Handle(line);
					if (reply != null)
						_output.WriteLine(reply.ToJsonString());
				}
			}
			finally
			{
				_client?.Dispose();
			}
		}

		// The reply to one message, or null for a notification.
		internal JsonObject Handle(string line)
		{
			JsonObject message;
			try
			{
				message = JsonNode.Parse(line) as JsonObject;
			}
			catch (JsonException)
			{
				return Failure(null, -32700, "Parse error");
			}
			if (message == null)
				return Failure(null, -32600, "Invalid Request");

			var id = message["id"]?.DeepClone();
			var method = (string)message["method"];
			var parameters = message["params"] as JsonObject ?? new JsonObject();

			// Notifications (no id), e.g. notifications/initialized, need no answer.
			if (id == null)
				return null;

			try
			{
				switch (method)
				{
					case "initialize":
						return Success(id, Initialize(parameters));
					case "ping":
						return Success(id, new JsonObject());
					case "tools/list":
						return Success(id, new JsonObject { ["tools"] = ToolList() });
					case "tools/call":
						return Success(id, CallTool((string)parameters["name"], parameters["arguments"] as JsonObject ?? new JsonObject()));
					default:
						return Failure(id, -32601, "Method not found: " + method);
				}
			}
			catch (UnknownToolException e)
			{
				return Failure(id, -32602, e.Message);
			}
		}

		JsonObject Initialize(JsonObject parameters)
		{
			var asked = (string)parameters["protocolVersion"];
			return new JsonObject
			{
				["protocolVersion"] = Protocols.Contains(asked) ? asked : LatestProtocol,
				["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
				["serverInfo"] = new JsonObject { ["name"] = "fuse-preview", ["version"] = _version },
				["instructions"] =
					"Sees and drives the Fuse app that 'fuse-preview' is previewing for " + _project + ". "
					+ "The preview must be running (fuse-preview <target>); saved .ux, JavaScript and TypeScript "
					+ "changes show in the app within a second, and .uno or native code changes rebuild the app. "
					+ "Look with get_element_tree (a compact list of what you can act on, numbered) and screenshot (marks: true "
					+ "draws the numbers), act with tap, swipe, scroll and type_text, then check get_log and get_problems after "
					+ "a change. Name elements by mark (the number), label (the text they show), target (a #name, tree path or "
					+ "UX file:line), or x and y; points are the screenshot's pixels. Actions answer once the app has settled; "
					+ "use wait for what takes longer, such as a page that loads.",
			};
		}

		// A tool: what it is called and does, its parameters' schema, and what runs it.
		sealed class Tool
		{
			public readonly string Name;
			public readonly string Description;
			public readonly Func<McpServer, JsonObject, JsonObject> Call;
			public readonly JsonObject Properties = new JsonObject();
			public readonly List<string> Required = new List<string>();
			public bool ReadOnly = true;

			public Tool(string name, string description, Func<McpServer, JsonObject, JsonObject> call)
			{
				Name = name;
				Description = description;
				Call = call;
			}

			public Tool Param(string name, JsonNode schema, bool required = false)
			{
				Properties[name] = schema;
				if (required)
					Required.Add(name);
				return this;
			}

			// The ways to name an element: see Where.
			public Tool Element(string prefix = "") =>
				Param("label", Text(prefix + LabelHelp)).Param("target", Text(prefix + TargetHelp)).Param("mark", Integer(MarkHelp));

			public Tool Point() => Param("x", Number(XHelp)).Param("y", Number("And from the top"));

			public Tool Acts()
			{
				ReadOnly = false;
				return this;
			}
		}

		static JsonObject Schema(string type, string description) => new JsonObject { ["type"] = type, ["description"] = description };
		static JsonObject Text(string description) => Schema("string", description);
		static JsonObject Number(string description) => Schema("number", description);
		static JsonObject Integer(string description) => Schema("integer", description);
		static JsonObject Bool(string description) => Schema("boolean", description);
		static JsonObject Choice(string description, params string[] values)
		{
			var schema = Text(description);
			schema["enum"] = new JsonArray(values.Select(v => (JsonNode)v).ToArray());
			return schema;
		}
		static JsonObject Direction(string description) => Choice(description, "up", "down", "left", "right");

		const string TargetHelp =
			"An element: its ux:Name with # (e.g. \"#submit\"), its path from get_element_tree (e.g. \"0/2/1\"), "
			+ "or the UX file and line its tag starts on (e.g. \"MainView.ux:12\", relative to the project)";

		const string LabelHelp =
			"Or the element by the text it shows: a Text's value, a Button's text, or a TextInput's placeholder. "
			+ "Exact matches (ignoring case) win over partial ones; if several elements match, the error lists them";

		const string XHelp = "Or a point, in points from the left, as in the screenshot";

		const string MarkHelp = "Or the element's number from the last get_element_tree or marked screenshot";

		// The host gives up on an answer after 15 seconds.
		const int MaxWaitSeconds = 12;

		static readonly Tool[] Tools =
		{
			new Tool("screenshot",
				"A PNG of the app as it is now, one pixel a point, so a pixel's x and y can be passed to tap. "
				+ "Taken once the app has settled. With marks, every element you can act on gets a numbered box, listed "
				+ "after the image; pass the number as mark to tap, type_text, scroll or swipe.",
				(s, a) => Flag(a, "marks") ? s.MarkedScreenshot() : Image(s.Ask(AppQuery.Screenshot, "")))
				.Param("marks", Bool("Number the elements you can act on")),

			new Tool("get_element_tree",
				"What is on screen, compactly: each element you can act on (tap, type, scroll, swipe, toggle, slide, drag) "
				+ "with a mark number, and the texts you can read, with label, ux:Name, place and size in points, UX file and line, "
				+ "and tree path. Elements scrolled out of view are counted, not listed. With full, every node as JSON instead.",
				(s, a) => Flag(a, "full") || Flag(a, "all") ? s.Json(s.Ask(AppQuery.Tree, Flag(a, "all") ? "all" : "")) : s.Screen())
				.Param("full", Bool("Every visual node as JSON, with paths, types and positions"))
				.Param("all", Bool("With full, also the nodes that are not drawn: triggers, behaviors, JavaScript")),

			new Tool("inspect_element",
				"One element as JSON: its layout and look (size, margins, alignment, colors, text...) and the data its bindings see.",
				(s, a) => s.Json(s.Ask(AppQuery.Inspect, s.Where(a, "inspect_element"))))
				.Element(),

			new Tool("tap",
				"Taps the app as a finger would (pressed, then released 50 ms later), so Clicked, Tapped and WhilePressed respond; "
				+ "with hold_seconds, a long press (LongPressed). Name what to tap by label, target, or x and y; an element is tapped in "
				+ "its middle. Native widgets that handle touches themselves, such as a TextInput's text field, do not respond; use "
				+ "type_text for those. Answers once what the tap set off has had time to show.",
				(s, a) => Plain(s.Ask(AppQuery.Tap, s.Where(a, "tap", point: true) + Option("hold", a["hold_seconds"]))))
				.Element().Point()
				.Param("hold_seconds", Number("How long to hold the finger down; 0.6 or more is a long press. Default 0.05"))
				.Acts(),

			new Tool("swipe",
				"Drags a finger across the app, for swipe gestures, PageControl pages, Draggable, Slider and other Fuse gestures. "
				+ "Starts at the middle of the app, or at the element or point given. Native scroll views ignore it; use scroll for those.",
				(s, a) => Plain(s.Ask(AppQuery.Swipe, s.Where(a, "swipe", point: true, optional: true)
					+ Option("direction", a["direction"]) + Option("distance", a["distance"]) + Option("seconds", a["seconds"]))))
				.Param("direction", Direction("The way the finger moves: up scrolls a list down, left goes to the next page"), required: true)
				.Element("Where to start: ").Point()
				.Param("distance", Number("How far the finger moves, in points. Default half the app's width or height"))
				.Param("seconds", Number("How long the move takes. Default 0.25; shorter is a flick"))
				.Acts(),

			new Tool("scroll",
				"Scrolls a ScrollView, by setting its position (works for native ScrollViews too). With a direction, scrolls the "
				+ "ScrollView named (or the one the element is in, or the first on screen) that way. Without one, scrolls the element "
				+ "into the middle of the ScrollView it is in, e.g. before tapping it. Answers with the position and how far it can scroll.",
				(s, a) => s.Scroll(a))
				.Element()
				.Param("direction", Direction("The way the content scrolls: down shows what is below"))
				.Param("amount", Number("How far, in points. Default most of the ScrollView's height or width"))
				.Acts(),

			new Tool("wait",
				"Waits until an element shows where a finger can reach it (or, with gone, until it does not): after "
				+ "navigating, or while something loads. Without an element, waits until nothing on screen moves or changes.",
				(s, a) => Plain(s.Ask(AppQuery.Wait, s.Where(a, "wait", optional: true)
					+ (Flag(a, "gone") ? "\ngone=true" : "")
					+ "\nseconds=" + Invariant(Math.Min(MaxWaitSeconds, a["seconds"]?.GetValue<double>() ?? 5)))))
				.Element()
				.Param("gone", Bool("Wait for it to go instead"))
				.Param("seconds", Number("How long to wait at most. Default 5, at most " + MaxWaitSeconds)),

			new Tool("type_text",
				"Sets a TextInput's value, as if the user had typed it; two-way bindings and ValueChanged see it. "
				+ "Name the input by label (its placeholder or current text) or target.",
				(s, a) => Plain(s.Ask(AppQuery.TypeText, s.Where(a, "type_text") + "\n" + ((string)a["text"] ?? ""))))
				.Element()
				.Param("text", Text("The text the input gets"), required: true)
				.Acts(),

			new Tool("run_javascript",
				"Runs JavaScript in the app's global scope and returns the result as text. require() works, "
				+ "e.g. require('FuseJS/Environment'); to reach a module's data, require() its file.",
				(s, a) => Plain(s.Ask(AppQuery.JavaScript, (string)a["code"] ?? "")))
				.Param("code", Text("The code"), required: true)
				.Acts(),

			new Tool("get_log",
				"What the preview printed: the app's console.log output and errors (lines starting with \"App:\"), "
				+ "UX compile errors, and rebuilds. Without since, the lines after the last get_log (the last "
				+ FirstLogLines + " lines the first time). The answer ends with the number to pass as since next time.",
				(s, a) => s.Log(a["since"]?.GetValue<long>()))
				.Param("since", Integer("The number of the first line wanted; 0 for all the preview kept")),

			new Tool("get_problems",
				"The errors and warnings the preview knows of in the project's files: UX that does not compile, "
				+ "Uno code that does not build, and errors the app reported while running, such as a broken binding.",
				(s, a) => s.Problems()),

			new Tool("get_stats",
				"How smoothly the app runs, measured over two seconds: frame rate, frame times, slow frames, and element count.",
				(s, a) => Plain(s.Ask(AppQuery.Stats, ""))),

			new Tool("set_debug_aid",
				"Turns a debugging aid on or off in every app: bounds (outlines every element), perf (a frame rate counter), "
				+ "triggers (logs triggers as they turn on and off), network (logs each fetch and XMLHttpRequest). Logs go to get_log.",
				(s, a) => s.SetDebugAid(a))
				.Param("aid", Choice("The aid", Fuse.Preview.Tools.All.ToArray()), required: true)
				.Param("on", Bool("On, or off"), required: true)
				.Acts(),
		};

		static JsonArray ToolList() => new JsonArray(Tools.Select(tool => (JsonNode)new JsonObject
		{
			["name"] = tool.Name,
			["description"] = tool.Description,
			["inputSchema"] = new JsonObject
			{
				["type"] = "object",
				["properties"] = tool.Properties.DeepClone(),
				["required"] = new JsonArray(tool.Required.Select(r => (JsonNode)r).ToArray()),
			},
			["annotations"] = new JsonObject { ["readOnlyHint"] = tool.ReadOnly },
		}).ToArray());

		sealed class UnknownToolException : Exception
		{
			public UnknownToolException(string message) : base(message) { }
		}

		// A tool's result; a preview that is not running, an app that cannot do it, or arguments
		// that make no sense are a result with isError, which the agent reads, not a protocol error.
		JsonObject CallTool(string name, JsonObject args)
		{
			var tool = Tools.FirstOrDefault(t => t.Name == name) ?? throw new UnknownToolException("Unknown tool: " + name);
			var missing = tool.Required.Where(r => args[r] == null).ToList();
			if (missing.Count > 0)
				return Result(name + " needs " + string.Join(" and ", missing) + ".", true);
			try
			{
				return tool.Call(this, args);
			}
			catch (Exception e) when (e is ArgumentException || e is PreviewControlException)
			{
				return Result(e.Message, true);
			}
			catch (Exception e) when (e is InvalidOperationException || e is FormatException || e is JsonException)
			{
				return Result("Bad arguments for " + name + ": " + e.Message, true);
			}
		}

		static bool Flag(JsonObject args, string name) => args[name]?.GetValue<bool>() == true;

		JsonObject Scroll(JsonObject args)
		{
			var where = Where(args, "scroll", optional: true);
			if (where.Length == 0 && args["direction"] == null)
				throw new ArgumentException("scroll needs a direction, or an element (label, target or mark) to bring into view.");
			return Plain(Ask(AppQuery.Scroll, where + Option("direction", args["direction"]) + Option("amount", args["amount"])));
		}

		JsonObject SetDebugAid(JsonObject args)
		{
			var aid = (string)args["aid"];
			if (!Fuse.Preview.Tools.All.Contains(aid))
				return Result("aid must be one of " + string.Join(", ", Fuse.Preview.Tools.All) + ".", true);
			return Plain(Send(new PreviewCommand(aid + (Flag(args, "on") ? PreviewCommand.OnSuffix : PreviewCommand.OffSuffix))));
		}

		// The element or point a tool acts on, as the app takes it: a mark's path, a label in
		// quotes, a target ("0/2/1", "#name" or "MainView.ux:12", files relative to the project),
		// or "x,y"; "" if it is optional and none was given.
		string Where(JsonObject args, string tool, bool point = false, bool optional = false)
		{
			if (args["mark"] != null)
			{
				var number = args["mark"].GetValue<int>();
				if (!_marks.TryGetValue(number, out var path))
					throw new ArgumentException("There is no mark " + number + (_marks.Count == 0
						? "; get_element_tree or screenshot with marks numbers the elements."
						: "; the marks go from 1 to " + _marks.Count + ". Ask again if the screen has changed."));
				return path;
			}

			var label = ((string)args["label"])?.Trim();
			if (!string.IsNullOrEmpty(label))
				return "\"" + label.Replace("\n", " ") + "\"";

			var target = ((string)args["target"])?.Trim();
			if (!string.IsNullOrEmpty(target))
				return Target(target);

			if (point && args["x"] != null && args["y"] != null)
				return Invariant(args["x"].GetValue<double>()) + "," + Invariant(args["y"].GetValue<double>());
			if (optional)
				return "";
			throw new ArgumentException(tool + " needs a label or a target" + (point ? ", or x and y." : "."));
		}

		// A file and line as the elements name their file: relative, with '/' even on Windows.
		static string Target(string target)
		{
			var colon = target.LastIndexOf(':');
			if (colon <= 0)
				return target.Trim('/');
			var file = target.Substring(0, colon);
			if (Path.IsPathFullyQualified(file))
				return target;
			file = file.Replace('\\', '/');
			return (file.StartsWith("./") ? file.Substring(2) : file) + target.Substring(colon);
		}

		// "\nname=value" for the app, or "" if the value was not given.
		static string Option(string name, JsonNode value)
		{
			if (value == null)
				return "";
			var text = value.GetValueKind() == JsonValueKind.Number ? Invariant(value.GetValue<double>()) : value.ToString();
			return "\n" + name + "=" + text.Replace("\n", " ");
		}

		static string Invariant(double value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);

		JsonObject Log(long? since)
		{
			if (since == null && _nextLogLine == null)
			{
				// The first time, the end of the log: find where it ends, then step back.
				var end = Send(new AppQuery(0, AppQuery.Log, long.MaxValue.ToString()));
				if (!end.Succeeded)
					return Result(end.Message, true);
				since = Math.Max(0, ParseLog(end.Message).Next - FirstLogLines);
			}

			var reply = Send(new AppQuery(0, AppQuery.Log, (since ?? _nextLogLine.Value).ToString()));
			if (!reply.Succeeded)
				return Result(reply.Message, true);
			var (lines, next) = ParseLog(reply.Message);
			_nextLogLine = next;

			var shown = lines.Where(line => !IsBuildNoise(line)).ToList();
			var text = new StringBuilder();
			foreach (var line in shown)
				text.Append(line).Append('\n');
			if (shown.Count < lines.Count)
				text.Append("(" + (lines.Count - shown.Count) + " lines of build progress and compiler warnings left out)\n");
			if (lines.Count == 0)
				text.Append("(nothing new)\n");
			text.Append("[next: " + next + "]");
			return Result(text.ToString(), false);
		}

		// What uno and Xcode or Gradle print while building that an agent has no use for: a line
		// per library built ("Building 12/90: Fuse.Nodes  0.11 s") and compiler warnings.
		static readonly Regex BuildProgress = new Regex(@"^Building \d+/\d+: ", RegexOptions.Compiled);

		internal static bool IsBuildNoise(string line) =>
			BuildProgress.IsMatch(line) || line.Contains(": warning: ") || line.StartsWith("ld: warning: ")
			|| line.StartsWith("warning: ");

		static (List<string> Lines, long Next) ParseLog(string json)
		{
			var node = JsonNode.Parse(json);
			return (node["lines"].AsArray().Select(l => (string)l).ToList(), (long)node["next"]);
		}

		// A connection that subscribes gets the current problems first.
		JsonObject Problems()
		{
			var projectDirectory = Path.GetDirectoryName(_project);
			using (var events = _connect(_project))
			{
				events.Subscribe();
				while (true)
				{
					var issues = events.ReadEvent().TryParse(ProjectIssues.MessageType, ProjectIssues.ReadDataFrom);
					if (!issues.HasValue)
						continue;
					var text = string.Join("\n", issues.Value.Issues.Select(i =>
						Path.GetRelativePath(projectDirectory, i.File) + ":" + i.Line + (i.Column > 0 ? ":" + i.Column : "")
						+ ": " + (i.IsError ? "error" : "warning") + ": " + i.Message));
					return Result(text.Length == 0 ? "No problems." : text, false);
				}
			}
		}

		PreviewControlReply Ask(string kind, string argument) =>
			WithClient(client => client.Ask(kind, argument));

		PreviewControlReply Send(IBinaryMessage message) =>
			WithClient(client => client.Send(message));

		// Connects when there is no connection, and once more when the preview went away since,
		// e.g. it was stopped and started again.
		PreviewControlReply WithClient(Func<PreviewControlClient, PreviewControlReply> use)
		{
			for (var attempt = 0; ; attempt++)
			{
				if (_client == null || !_client.IsConnected)
				{
					_client?.Dispose();
					_client = _connect(_project);
				}
				try
				{
					return use(_client);
				}
				catch (PreviewControlException) when (attempt == 0)
				{
					_client.Dispose();
					_client = null;
				}
			}
		}

		// The compact list of what is on screen, numbering the elements to act on as marks.
		JsonObject Screen()
		{
			var reply = Ask(AppQuery.Tree, "actionable");
			if (!reply.Succeeded)
				return Result(reply.Message, true);
			return Result(ScreenText(reply.Message, out _), false);
		}

		// The screenshot with the marks drawn, then the list they number.
		JsonObject MarkedScreenshot()
		{
			var shot = Ask(AppQuery.Screenshot, "");
			if (!shot.Succeeded)
				return Result(shot.Message, true);
			var screen = Ask(AppQuery.Tree, "actionable");
			if (!screen.Succeeded)
				return Image(shot);

			var text = ScreenText(screen.Message, out var marks);
			var marked = ScreenshotMarks.Draw(Convert.FromBase64String(shot.Message), marks);
			if (marked == null)
				text = "(The marks could not be drawn on this image.)\n" + text;
			return Content(ImageContent(marked != null ? Convert.ToBase64String(marked) : shot.Message), TextContent(text));
		}

		// The app's {"w","h","items","hidden"} as lines, the things to act on numbered:
		//   [3] tap     Panel #addOne "Add one"  at 20,122 362×44  MainView.ux:19  (1/0/0/1)
		//       text    Text "Count: 0"  at 20,82 362×28.7  MainView.ux:18  (1/0/0/0)
		// A label as JSON text, or "icon U+E8B6" for glyphs of an icon font, which show as nothing
		// readable.
		internal static string Label(string label)
		{
			var glyphs = new List<string>();
			foreach (var rune in label.EnumerateRunes())
			{
				var c = rune.Value;
				if (c >= 0xE000 && c <= 0xF8FF || c >= 0xF0000)
					glyphs.Add("U+" + c.ToString("X4"));
				else if (c != ' ')
					return JsonSerializer.Serialize(label, Readable);
			}
			return glyphs.Count > 0 ? "icon " + string.Join(" ", glyphs) : JsonSerializer.Serialize(label, Readable);
		}

		internal string ScreenText(string json, out List<ScreenshotMarks.Mark> marks)
		{
			var screen = JsonNode.Parse(json);
			var items = screen["items"].AsArray();
			marks = new List<ScreenshotMarks.Mark>();
			_marks.Clear();

			var text = new StringBuilder();
			text.Append("Screen " + Num(screen["w"]) + "×" + Num(screen["h"]) + " points. [n] is a mark: pass it as mark to tap, "
				+ "type_text, scroll or swipe.\n");
			foreach (var item in items)
			{
				var does = (string)item["does"];
				var number = 0;
				if (does != "text")
				{
					number = _marks.Count + 1;
					_marks[number] = (string)item["path"];
					marks.Add(new ScreenshotMarks.Mark(number, (double)item["x"], (double)item["y"], (double)item["w"], (double)item["h"],
						Right: does == "scroll" || does == "swipe"));
				}

				text.Append((number > 0 ? ("[" + number + "]").PadRight(5) : "     ") + does.PadRight(7) + " " + (string)item["type"]);
				if (item["name"] != null)
					text.Append(" #" + (string)item["name"]);
				if (item["label"] != null)
					text.Append(" " + Label((string)item["label"]));
				text.Append("  at " + Num(item["x"]) + "," + Num(item["y"]) + " " + Num(item["w"]) + "×" + Num(item["h"]));
				if (item["file"] != null)
					text.Append("  " + (string)item["file"] + ":" + (int)item["line"]);
				text.Append("  (" + (string)item["path"] + ")\n");
			}

			var hidden = (int)screen["hidden"];
			if (hidden > 0)
				text.Append(hidden + " more scrolled out of view; scroll to reach them.\n");
			if (items.Count == 0)
				text.Append("Nothing to act on or read is on screen.\n");
			return text.ToString().TrimEnd('\n');
		}

		static string Num(JsonNode value) => Invariant((double)value);

		// Quotes text as JSON does, leaving what is not ASCII as it is.
		static readonly JsonSerializerOptions Readable =
			new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

		JsonObject Json(PreviewControlReply reply) =>
			reply.Succeeded
				? Result(AppViews.WithUxNames(reply.Message, Path.GetDirectoryName(_project)), false)
				: Result(reply.Message, true);

		static JsonObject Plain(PreviewControlReply reply) => Result(reply.Message, !reply.Succeeded);

		static JsonObject Image(PreviewControlReply reply) =>
			reply.Succeeded ? Content(ImageContent(reply.Message)) : Result(reply.Message, true);

		static JsonObject Result(string text, bool isError) => Content(isError, TextContent(text));

		static JsonObject Content(params JsonObject[] content) => Content(false, content);

		static JsonObject Content(bool isError, params JsonObject[] content) => new JsonObject
		{
			["content"] = new JsonArray(content),
			["isError"] = isError,
		};

		static JsonObject TextContent(string text) => new JsonObject { ["type"] = "text", ["text"] = text };

		static JsonObject ImageContent(string base64Png) =>
			new JsonObject { ["type"] = "image", ["data"] = base64Png, ["mimeType"] = "image/png" };

		static JsonObject Success(JsonNode id, JsonNode result) => new JsonObject
		{
			["jsonrpc"] = "2.0",
			["id"] = id,
			["result"] = result,
		};

		static JsonObject Failure(JsonNode id, int code, string message) => new JsonObject
		{
			["jsonrpc"] = "2.0",
			["id"] = id,
			["error"] = new JsonObject { ["code"] = code, ["message"] = message },
		};
	}
}
