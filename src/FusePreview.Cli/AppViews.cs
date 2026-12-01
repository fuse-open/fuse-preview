using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Fuse.Preview;
using Outracks.Simulator.Protocol;

namespace FusePreview.Cli
{
	// 'fuse-preview tree', 'inspect', 'js' and 'stats': asks the running app (the one that
	// connected first) and prints its answer for a person, or as the app's JSON with --json.
	static class AppViews
	{
		public static int Run(PreviewControlClient client, ControlOptions options, string file, string project)
		{
			if (options.Command == ControlOptions.JavaScript)
				return options.Code != null ? Evaluate(client, options.Code) : Prompt(client);

			if (options.Command == ControlOptions.Stats)
				return Stats(client);

			var reply = options.Command == ControlOptions.Tree
				? client.Ask(AppQuery.Tree, options.All ? "all" : "")
				: client.Ask(AppQuery.Inspect, file != null ? file + ":" + options.Line : options.TreePath);
			if (!reply.Succeeded)
			{
				Console.Error.WriteLine(reply.Message);
				return 1;
			}

			var names = new UxNames(Path.GetDirectoryName(project));
			if (options.Json)
				Console.WriteLine(WithUxNames(reply.Message, names));
			else
			{
				using (var json = JsonDocument.Parse(reply.Message))
				{
					if (options.Command == ControlOptions.Tree)
						PrintTree(json.RootElement, 0, names);
					else
						PrintElement(json.RootElement, names);
				}
			}
			return 0;
		}

		static int Stats(PreviewControlClient client)
		{
			var reply = client.Ask(AppQuery.Stats, "");
			if (!reply.Succeeded)
			{
				Console.Error.WriteLine(reply.Message);
				return 1;
			}
			using (var json = JsonDocument.Parse(reply.Message))
			{
				var s = json.RootElement;
				Console.WriteLine("Over " + s.GetProperty("seconds").GetRawText() + " s: "
					+ s.GetProperty("frames").GetRawText() + " frames, " + s.GetProperty("fps").GetRawText() + " fps");
				Console.WriteLine("Frame time: average " + s.GetProperty("average").GetRawText() + " ms, longest "
					+ s.GetProperty("longest").GetRawText() + " ms; " + s.GetProperty("slow").GetRawText()
					+ " frames over 33 ms (a dropped frame or more at 30 fps)");
				Console.WriteLine("Elements: " + s.GetProperty("elements").GetRawText() + ", " + s.GetProperty("visible").GetRawText() + " visible");
			}
			return 0;
		}

		static int Evaluate(PreviewControlClient client, string code)
		{
			var reply = client.Ask(AppQuery.JavaScript, code);
			(reply.Succeeded ? Console.Out : Console.Error).WriteLine(reply.Message);
			return reply.Succeeded ? 0 : 1;
		}

		// Reads code a line at a time until the input ends or '.exit'.
		static int Prompt(PreviewControlClient client)
		{
			var interactive = !Console.IsInputRedirected;
			if (interactive)
				Console.WriteLine("JavaScript in the running app; require() works, e.g. require('FuseJS/Environment'). Type .exit to leave.");
			while (true)
			{
				if (interactive)
					Console.Write("> ");
				var line = Console.ReadLine();
				if (line == null || line.Trim() == ".exit")
					return 0;
				if (line.Trim().Length == 0)
					continue;
				Evaluate(client, line);
			}
		}

		// One line a node, indented by depth: name, size, where it comes from, its place.
		static void PrintTree(JsonElement node, int depth, UxNames names)
		{
			var line = new StringBuilder(new string(' ', depth * 2));
			line.Append(Label(node, names));
			if (node.TryGetProperty("text", out var text))
				line.Append(" \"" + text.GetString().Replace("\n", "\\n") + "\"");
			if (node.TryGetProperty("w", out var w) && node.TryGetProperty("h", out var h))
				line.Append("  " + w.GetRawText() + "×" + h.GetRawText());
			if (node.TryGetProperty("file", out var file))
				line.Append("  " + file.GetString() + ":" + node.GetProperty("line").GetInt32());
			if (node.TryGetProperty("visible", out var visible) && !visible.GetBoolean())
				line.Append("  hidden");
			line.Append("  [" + PlaceOf(node) + "]");
			Console.WriteLine(line.ToString());

			if (node.TryGetProperty("children", out var children))
				foreach (var child in children.EnumerateArray())
					PrintTree(child, depth + 1, names);
		}

		static void PrintElement(JsonElement node, UxNames names)
		{
			var header = Label(node, names);
			if (node.TryGetProperty("file", out var file))
				header += "  " + file.GetString() + ":" + node.GetProperty("line").GetInt32();
			Console.WriteLine(header + "  [" + PlaceOf(node) + "]");

			var properties = node.GetProperty("properties");
			var width = 0;
			foreach (var p in properties.EnumerateArray())
				width = Math.Max(width, p[0].GetString().Length);
			foreach (var p in properties.EnumerateArray())
				Console.WriteLine("  " + p[0].GetString().PadRight(width + 2) + p[1].GetString());

			// Nearest first: a binding takes a name from the first that has it.
			Console.WriteLine();
			var data = node.GetProperty("data");
			if (data.GetArrayLength() == 0)
				Console.WriteLine("No data for bindings.");
			foreach (var source in data.EnumerateArray())
				Console.WriteLine("Data from " + source.GetProperty("from").GetString() + ":" + Environment.NewLine
					+ "  " + source.GetProperty("value").GetString().Replace("\n", "\n  "));
		}

		// The app's JSON with each node's name as written in the UX added ("ux"), where it is
		// not its type, e.g. "MyCard" for a Panel that is a MyCard.
		internal static string WithUxNames(string json, string projectDirectory) =>
			WithUxNames(json, new UxNames(projectDirectory));

		static string WithUxNames(string json, UxNames names)
		{
			var root = JsonNode.Parse(json);
			AddUxNames(root, names);
			return root.ToJsonString();
		}

		static void AddUxNames(JsonNode node, UxNames names)
		{
			if (node?["file"] != null)
			{
				var written = names.WrittenName((string)node["file"], (int)node["line"], (string)node["type"]);
				if (written != null)
					node["ux"] = written;
			}
			if (node?["children"] is JsonArray children)
				foreach (var child in children)
					AddUxNames(child, names);
		}

		// The type, or the component it is an instance of as the UX names it ("MyCard (Panel)"),
		// with its ux:Name.
		static string Label(JsonElement node, UxNames names)
		{
			var type = node.GetProperty("type").GetString();
			var label = type;
			if (node.TryGetProperty("file", out var file))
			{
				var written = names.WrittenName(file.GetString(), node.GetProperty("line").GetInt32(), type);
				if (written != null)
					label = written + " (" + type + ")";
			}
			if (node.TryGetProperty("name", out var name))
				label += " #" + name.GetString();
			return label;
		}

		static string PlaceOf(JsonElement node)
		{
			var path = node.GetProperty("path").GetString();
			return path.Length == 0 ? "root" : path;
		}

		// The element names written in the project's UX files, by file and line, read once.
		sealed class UxNames
		{
			readonly string _projectDirectory;
			readonly Dictionary<string, string> _texts = new Dictionary<string, string>();

			public UxNames(string projectDirectory)
			{
				_projectDirectory = projectDirectory;
			}

			// The name written at the line when it is not the type's, e.g. a ux:Class of it.
			public string WrittenName(string file, int line, string type)
			{
				var written = At(file, line);
				return written != null && written != type && !written.EndsWith("." + type) ? written : null;
			}

			string At(string file, int line)
			{
				if (!_texts.TryGetValue(file, out var text))
				{
					try
					{
						text = File.ReadAllText(Path.Combine(_projectDirectory, file));
					}
					catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
					{
						text = null;
					}
					_texts[file] = text;
				}
				return text == null ? null : UxElement.At(new StringReader(text), line)?.Name;
			}
		}
	}
}
