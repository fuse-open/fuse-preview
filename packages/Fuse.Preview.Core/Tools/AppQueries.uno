using Uno;
using Uno.Collections;
using Uno.Text;
using Uno.UX;
using Fuse;
using Fuse.Controls;
using Fuse.Elements;

namespace Outracks.Simulator.Client
{
	using Protocol;

	// Answers what fuse-preview asks about the running app (AppQuery): its element tree, one
	// element's properties and the data its bindings see, JavaScript (PreviewConsole), and
	// changes to an element's properties (AppEdits); taps, swipes, scrolling and typing go to
	// AppInput, and what is on screen to AppScreen. Nodes are named by their path: the index of
	// each among its parent's children, e.g. "0/2/1".
	static class AppQueries
	{
		const int MaxNodes = 5000;

		public static void Answer(AppQuery query)
		{
			try
			{
				if (query.Kind == AppQuery.Tree && query.Argument == "actionable")
					Send(query.Id, true, AppScreen.Actionable());
				else if (query.Kind == AppQuery.Tree)
					Send(query.Id, true, Tree(query.Argument == "all"));
				else if (query.Kind == AppQuery.Wait)
					AppScreen.Wait(query.Id, query.Argument);
				else if (query.Kind == AppQuery.Inspect)
				{
					string error;
					var json = Inspect(query.Argument, out error);
					Send(query.Id, json != null, json ?? error);
				}
				else if (query.Kind == AppQuery.JavaScript)
					PreviewConsole.Evaluate(query.Id, query.Argument);
				else if (query.Kind == AppQuery.Stats)
					new StatsSampler(query.Id).Start();
				else if (query.Kind == AppQuery.Set)
					AppEdits.Answer(query);
				else if (query.Kind == AppQuery.Outline)
				{
					var parts = query.Argument.Split('\n');
					Application.Instance.SetHighlightPath(parts[0], parts.Length > 1 ? parts[1] : null, parts.Length > 2 ? int.Parse(parts[2]) : 0);
					Send(query.Id, true, "{}");
				}
				else if (query.Kind == AppQuery.Tap)
					AppInput.Tap(query.Id, query.Argument);
				else if (query.Kind == AppQuery.Swipe)
					AppInput.Swipe(query.Id, query.Argument);
				else if (query.Kind == AppQuery.Scroll)
					AppInput.Scroll(query.Id, query.Argument);
				else if (query.Kind == AppQuery.TypeText)
					AppInput.TypeText(query.Id, query.Argument);
				else if (query.Kind == AppQuery.Screenshot)
					AppScreen.Screenshot(query.Id);
				else
					Send(query.Id, false, "This app cannot answer '" + query.Kind + "'; it was built by an older fuse-preview.");
			}
			catch (Exception e)
			{
				Send(query.Id, false, e.Message);
			}
		}

		// Questions the developer menu asks, answered here rather than sent to the host. Their ids
		// are negative, so they never meet the host's.
		static readonly Dictionary<int, Action<bool, string>> _local = new Dictionary<int, Action<bool, string>>();
		static int _lastLocalId;

		// onAnswer is called on the UI thread.
		internal static void AskHere(string kind, string argument, Action<bool, string> onAnswer)
		{
			var id = 0;
			lock (_local)
			{
				id = --_lastLocalId;
				_local[id] = onAnswer;
			}
			Answer(new AppQuery(id, kind, argument));
		}

		// Any thread: JavaScript answers on its own.
		internal static void Send(int id, bool succeeded, string text)
		{
			if (id < 0)
				UpdateManager.PostAction(new LocalAnswer(id, succeeded, text).Deliver);
			else
				Application.Instance.SendToHost(new AppAnswer(id, succeeded, text));
		}

		sealed class LocalAnswer
		{
			readonly int _id;
			readonly bool _succeeded;
			readonly string _text;

			public LocalAnswer(int id, bool succeeded, string text)
			{
				_id = id;
				_succeeded = succeeded;
				_text = text;
			}

			public void Deliver()
			{
				Action<bool, string> onAnswer = null;
				lock (_local)
				{
					if (_local.TryGetValue(_id, out onAnswer))
						_local.Remove(_id);
				}
				if (onAnswer != null)
					onAnswer(_succeeded, _text);
			}
		}

		internal static Node Root
		{
			get { return Context.App; }
		}

		// {"path","type","name","file","line","w","h","visible","text","children":[...]}
		static string Tree(bool all)
		{
			if (Root == null)
				throw new Exception("The app is not running yet.");
			var json = new StringBuilder();
			var count = 0;
			WriteNode(json, Root, "", all, ref count);
			return json.ToString();
		}

		static void WriteNode(StringBuilder json, Node node, string path, bool all, ref int count)
		{
			count++;
			json.Append("{");
			WriteSummary(json, node, path);

			var visual = node as Visual;
			if (visual != null && count < MaxNodes)
			{
				json.Append(",\"children\":[");
				var first = true;
				var index = 0;
				for (var child = visual.FirstChild<Node>(); child != null; child = child.NextSibling<Node>(), index++)
				{
					if (!all && !(child is Visual))
						continue;
					if (count >= MaxNodes)
						break;
					if (!first)
						json.Append(",");
					first = false;
					WriteNode(json, child, Join(path, index), all, ref count);
				}
				json.Append("]");
			}
			json.Append("}");
		}

		static void WriteSummary(StringBuilder json, Node node, string path)
		{
			Field(json, "path", path, false);
			Field(json, "type", TypeName(node), true);
			var name = NameOf(node);
			if (name != null)
				Field(json, "name", name, true);
			var file = SourceFile(node);
			if (file != null)
			{
				Field(json, "file", file, true);
				json.Append(",\"line\":" + node.SourceLineNumber);
			}
			var element = node as Element;
			if (element != null)
			{
				// Where it is in the app, in points, as taps and screenshots have them.
				var at = AppInput.ToApp(element, float2(0));
				json.Append(",\"x\":" + Number(at.X) + ",\"y\":" + Number(at.Y));
				json.Append(",\"w\":" + Number(element.ActualSize.X) + ",\"h\":" + Number(element.ActualSize.Y));
			}
			var visual = node as Visual;
			if (visual != null)
				json.Append(",\"visible\":" + (visual.IsVisible ? "true" : "false"));
			var text = TextOf(node);
			if (text != null)
				Field(json, "text", Shorten(text), true);
			var input = node as TextInput;
			if (input != null && !string.IsNullOrEmpty(input.PlaceholderText))
				Field(json, "placeholder", Shorten(input.PlaceholderText), true);
		}

		// What the element shows: a text's value, a button's text or what is typed in an input.
		internal static string TextOf(Node node)
		{
			var input = node as TextInput;
			if (input != null)
				return input.Value;
			var button = node as ButtonBase;
			if (button != null)
				return button.Text;
			var text = node as TextControl;
			return text != null ? text.Value : null;
		}

		internal static string Shorten(string text)
		{
			return text.Length > 60 ? text.Substring(0, 60) + "…" : text;
		}

		// {summary..., "properties":[[name, value]...], "data":[{"from", "value"}...]}
		static string Inspect(string argument, out string error)
		{
			string path;
			var node = Find(argument, out path, out error);
			if (node == null)
				return null;

			var json = new StringBuilder("{");
			WriteSummary(json, node, path);
			json.Append(",\"properties\":[");
			var properties = Properties(node);
			for (var i = 0; i < properties.Count; i += 2)
			{
				if (i > 0)
					json.Append(",");
				json.Append("[" + Quote(properties[i]) + "," + Quote(properties[i + 1]) + "]");
			}
			json.Append("]");

			WriteData(json, node);
			json.Append("}");
			return json.ToString();
		}

		// Where a node is in the tree, as Find takes it; null if it is not in the app's tree.
		internal static string PathOf(Node node)
		{
			var path = "";
			while (node != Root)
			{
				var parent = node == null ? null : node.Parent;
				if (parent == null)
					return null;
				var index = 0;
				for (var child = parent.FirstChild<Node>(); child != null && child != node; child = child.NextSibling<Node>())
					index++;
				path = path.Length == 0 ? index.ToString() : index + "/" + path;
				node = parent;
			}
			return path;
		}

		// A path ("0/2/1"), a UX file and line ("Pages/Home.ux:12", the first element made from it),
		// a ux:Name ("#menu"), or the text an element shows, in quotes ("\"Sign in\""). error says
		// why nothing was found, or lists the elements when several show the text.
		internal static Node Find(string argument, out string error)
		{
			string path;
			return Find(argument, out path, out error);
		}

		internal static Node Find(string argument, out string path, out string error)
		{
			path = "";
			error = null;
			var text = argument.Trim();
			if (text.Length > 1 && text[0] == '#')
			{
				var named = FindFirst(Root, "", text.Substring(1), null, 0, out path);
				if (named == null)
					error = "No element has ux:Name=\"" + text.Substring(1) + "\".";
				return named;
			}
			if (IsLabel(text))
				return FindLabel(text.Substring(1, text.Length - 2), out path, out error);

			var node = FindPathOrSource(text, out path);
			if (node == null)
				error = text.IndexOf(':') >= 0
					? "No element on screen was made from " + text + "."
					: "There is no element at " + text + "; the tree may have changed, ask for it again.";
			return node;
		}

		static bool IsLabel(string text)
		{
			return text.Length > 1 && text[0] == '"' && text[text.Length - 1] == '"';
		}

		// Whether a finger can reach an element named so; a text that several elements show counts.
		internal static bool Shows(string argument, out Element shown)
		{
			shown = null;
			var text = argument.Trim();
			if (IsLabel(text))
			{
				foreach (var match in LabelMatches(text.Substring(1, text.Length - 2)))
					if (AppInput.WhyNotShown(match.Element) == null)
					{
						shown = match.Element;
						return true;
					}
				return false;
			}

			string error;
			shown = Find(text, out error) as Element;
			return shown != null && shown.IsVisible && AppInput.HasArea(shown) && AppInput.WhyNotShown(shown) == null;
		}

		// The text an element shows: a Text's value, a Button's text, or an empty TextInput's
		// placeholder. Null for the rest.
		internal static string LabelOf(Node node)
		{
			var input = node as TextInput;
			return input != null && string.IsNullOrEmpty(input.Value) ? input.PlaceholderText : TextOf(node);
		}

		// Whether text is only glyphs of Unicode's private use areas, which icon fonts draw
		// pictures with, and spaces.
		internal static bool IsIcon(string text)
		{
			var glyphs = 0;
			for (var i = 0; i < text.Length; i++)
			{
				var c = (int)text[i];
				if (c >= 0xE000 && c <= 0xF8FF)
					glyphs++;
				// Planes 15 and 16, as surrogate pairs.
				else if (c >= 0xDB80 && c <= 0xDBFF && i + 1 < text.Length)
				{
					glyphs++;
					i++;
				}
				else if (c != ' ')
					return false;
			}
			return glyphs > 0;
		}

		sealed class Match
		{
			public readonly Element Element;
			public readonly string Path;

			public Match(Element element, string path)
			{
				Element = element;
				Path = path;
			}
		}

		// The one element that shows label; of several, the one a finger can reach, if only one can.
		static Node FindLabel(string label, out string path, out string error)
		{
			path = null;
			error = null;
			var matches = LabelMatches(label);
			var only = matches.Count == 1 ? matches[0] : OnlyReachable(matches);
			if (only != null)
			{
				path = only.Path;
				return only.Element;
			}

			if (matches.Count == 0)
			{
				error = "No visible element shows \"" + label + "\".";
				return null;
			}
			var list = new StringBuilder();
			for (var i = 0; i < matches.Count && i < 6; i++)
			{
				var hidden = AppInput.WhyNotShown(matches[i].Element);
				list.Append("\n  " + matches[i].Path + "  " + Describe(matches[i].Element) + "  \"" + LabelOf(matches[i].Element) + "\""
					+ (hidden != null ? "  (" + hidden + ")" : ""));
			}
			if (matches.Count > 6)
				list.Append("\n  ...");
			error = matches.Count + " elements show \"" + label + "\"; name one by its path or #name:" + list.ToString();
			return null;
		}

		static Match OnlyReachable(List<Match> matches)
		{
			Match only = null;
			foreach (var match in matches)
				if (AppInput.WhyNotShown(match.Element) == null)
				{
					if (only != null)
						return null;
					only = match;
				}
			return only;
		}

		// The visible elements that show exactly label (ignoring case and the spaces around it),
		// else those whose text contains it. An element's own text counts before its children's,
		// so a Button and the Text inside it are one match.
		static List<Match> LabelMatches(string label)
		{
			var exact = new List<Match>();
			var partial = new List<Match>();
			var wanted = label.Trim().ToLower();
			if (wanted.Length > 0)
				CollectLabels(Root, "", wanted, exact, partial);
			return exact.Count > 0 ? exact : partial;
		}

		static void CollectLabels(Node node, string path, string wanted, List<Match> exact, List<Match> partial)
		{
			var visual = node as Visual;
			if (visual == null || !visual.IsVisible)
				return;

			var element = node as Element;
			var label = element != null && AppInput.HasArea(element) ? LabelOf(node) : null;
			if (label != null)
			{
				var shown = label.Trim().ToLower();
				if (shown == wanted)
				{
					exact.Add(new Match(element, path));
					return;
				}
				if (shown.IndexOf(wanted) >= 0)
				{
					partial.Add(new Match(element, path));
					return;
				}
			}

			var index = 0;
			for (var child = visual.FirstChild<Node>(); child != null; child = child.NextSibling<Node>(), index++)
				CollectLabels(child, Join(path, index), wanted, exact, partial);
		}

		static Node FindPathOrSource(string argument, out string path)
		{
			path = "";
			var colon = argument.LastIndexOf(':');
			if (colon > 0)
			{
				var file = argument.Substring(0, colon).Replace('\\', '/');
				var line = int.Parse(argument.Substring(colon + 1));
				return FindFirst(Root, "", null, file, line, out path);
			}

			var node = Root;
			if (argument.Trim().Length == 0)
				return node;
			foreach (var part in argument.Split('/'))
			{
				var visual = node as Visual;
				var wanted = int.Parse(part);
				node = null;
				if (visual == null)
					return null;
				var index = 0;
				for (var child = visual.FirstChild<Node>(); child != null; child = child.NextSibling<Node>(), index++)
					if (index == wanted)
					{
						node = child;
						break;
					}
				if (node == null)
					return null;
			}
			path = argument;
			return node;
		}

		// The first node, depth first, with the ux:Name name, or, when name is null, made from file
		// and line.
		static Node FindFirst(Node node, string path, string name, string file, int line, out string found)
		{
			found = null;
			var isIt = name != null ? NameOf(node) == name : node.SourceLineNumber == line && SourceFile(node) == file;
			if (isIt)
			{
				found = path;
				return node;
			}
			var visual = node as Visual;
			if (visual == null)
				return null;
			var index = 0;
			for (var child = visual.FirstChild<Node>(); child != null; child = child.NextSibling<Node>(), index++)
			{
				var match = FindFirst(child, Join(path, index), name, file, line, out found);
				if (match != null)
					return match;
			}
			return null;
		}

		// Name, value, name, value...: what decides where an element is and how it looks.
		internal static List<string> Properties(Node node)
		{
			var p = new List<string>();
			var visual = node as Visual;
			var element = node as Element;
			if (element != null)
			{
				Add(p, "ActualSize", Number(element.ActualSize.X) + " × " + Number(element.ActualSize.Y));
				Add(p, "ActualPosition", Number(element.ActualPosition.X) + ", " + Number(element.ActualPosition.Y));
				Add(p, "Width", SizeText(element.Width));
				Add(p, "Height", SizeText(element.Height));
				Add(p, "MinWidth", SizeText(element.MinWidth));
				Add(p, "MinHeight", SizeText(element.MinHeight));
				Add(p, "MaxWidth", SizeText(element.MaxWidth));
				Add(p, "MaxHeight", SizeText(element.MaxHeight));
				Add(p, "Margin", Vector(element.Margin));
				Add(p, "Padding", Vector(element.Padding));
				Add(p, "Alignment", AlignmentText(element.Alignment));
				Add(p, "Visibility", element.Visibility == Visibility.Visible ? "Visible" : element.Visibility == Visibility.Hidden ? "Hidden" : "Collapsed");
				Add(p, "Opacity", Number(element.Opacity));
				Add(p, "HitTestMode", HitTestText(element.HitTestMode));
				Add(p, "ClipToBounds", element.ClipToBounds ? "true" : "false");
			}
			if (visual != null)
			{
				Add(p, "IsVisible", visual.IsVisible ? "true" : "false");
				Add(p, "IsEnabled", visual.IsEnabled ? "true" : "false");
				Add(p, "Layer", visual.Layer == Layer.Background ? "Background" : visual.Layer == Layer.Overlay ? "Overlay" : visual.Layer == Layer.Underlay ? "Underlay" : "Layout");
			}
			var text = node as TextControl;
			if (text != null)
			{
				Add(p, "Value", text.Value ?? "");
				Add(p, "FontSize", Number(text.FontSize));
				Add(p, "Color", ColorText(text.Color));
				Add(p, "TextWrapping", text.TextWrapping == TextWrapping.Wrap ? "Wrap" : "NoWrap");
				Add(p, "TextAlignment", text.TextAlignment == TextAlignment.Center ? "Center" : text.TextAlignment == TextAlignment.Right ? "Right" : "Left");
			}
			var panel = node as Panel;
			if (panel != null)
				Add(p, "Color", ColorText(panel.Color));
			var shape = node as Shape;
			if (shape != null)
				Add(p, "Color", ColorText(shape.Color));
			var rectangle = node as Rectangle;
			if (rectangle != null)
				Add(p, "CornerRadius", Vector(rectangle.CornerRadius));
			return p;
		}

		// Enums print as numbers on device builds, so their names are spelled out here.
		internal static string AlignmentText(Alignment alignment)
		{
			switch (alignment)
			{
				case Alignment.Left: return "Left";
				case Alignment.HorizontalCenter: return "HorizontalCenter";
				case Alignment.Right: return "Right";
				case Alignment.Top: return "Top";
				case Alignment.VerticalCenter: return "VerticalCenter";
				case Alignment.Bottom: return "Bottom";
				case Alignment.TopLeft: return "TopLeft";
				case Alignment.TopCenter: return "TopCenter";
				case Alignment.TopRight: return "TopRight";
				case Alignment.CenterLeft: return "CenterLeft";
				case Alignment.Center: return "Center";
				case Alignment.CenterRight: return "CenterRight";
				case Alignment.BottomLeft: return "BottomLeft";
				case Alignment.BottomCenter: return "BottomCenter";
				case Alignment.BottomRight: return "BottomRight";
				default: return "Default";
			}
		}

		internal static string HitTestText(HitTestMode mode)
		{
			switch (mode)
			{
				case HitTestMode.None: return "None";
				case HitTestMode.LocalVisual: return "LocalVisual";
				case HitTestMode.LocalBounds: return "LocalBounds";
				case HitTestMode.Children: return "Children";
				case HitTestMode.LocalVisualAndChildren: return "LocalVisualAndChildren";
				case HitTestMode.LocalBoundsAndChildren: return "LocalBoundsAndChildren";
				default: return ((int)mode).ToString();
			}
		}

		static void Add(List<string> list, string name, string value)
		{
			list.Add(name);
			list.Add(value);
		}

		// The data the node's bindings can see, nearest first, as Fuse looks it up: what the
		// context parents give their subtree (e.g. an Each item) and what their other children
		// give their siblings (e.g. a JavaScript's exports), for both the data context and named
		// lookups ({name}). Each with where it comes from.
		static void WriteData(StringBuilder json, Node node)
		{
			json.Append(",\"data\":[");
			var data = Data(node);
			for (var i = 0; i < data.Count; i += 2)
				json.Append((i > 0 ? "," : "") + "{\"from\":" + Quote(data[i]) + ",\"value\":" + Quote(data[i + 1]) + "}");
			json.Append("]");
		}

		// Where each comes from, then the data as text: from, value, from, value...
		internal static List<string> Data(Node node)
		{
			var found = new List<string>();
			var seen = new List<object>();
			for (var n = node; n != null; n = n.ContextParent)
			{
				var parent = n.ContextParent;
				if (parent == null)
					break;

				// Named lookups go on past a data context, e.g. from an Each item to the page's
				// JavaScript, so the walk only ends where both kinds of lookup end.
				var subtree = parent as Node.ISubtreeDataProvider;
				if (subtree != null)
				{
					var primeStops = Collect(found, seen, parent, subtree, n, Node.DataType.Prime);
					var keyStops = Collect(found, seen, parent, subtree, n, Node.DataType.Key);
					if (primeStops && keyStops)
						break;
				}

				var visual = parent as Visual;
				if (visual == null)
					continue;
				var stop = false;
				for (var sibling = visual.LastChild<Node>(); sibling != null && !stop; sibling = sibling.PreviousSibling<Node>())
				{
					var provider = sibling as Node.ISiblingDataProvider;
					if (provider != null)
					{
						var primeStops = Collect(found, seen, sibling, provider, Node.DataType.Prime);
						var keyStops = Collect(found, seen, sibling, provider, Node.DataType.Key);
						stop = primeStops && keyStops;
					}
				}
				if (stop)
					break;
			}
			return found;
		}

		// True when the lookup stops here.
		static bool Collect(List<string> found, List<object> seen, Node from, Node.ISubtreeDataProvider provider, Node child, Node.DataType type)
		{
			object data;
			var result = provider.TryGetDataProvider(child, type, out data);
			Found(found, seen, from, data);
			return result != Node.ContextDataResult.Continue;
		}

		static bool Collect(List<string> found, List<object> seen, Node from, Node.ISiblingDataProvider provider, Node.DataType type)
		{
			object data;
			var result = provider.TryGetDataProvider(type, out data);
			Found(found, seen, from, data);
			return result != Node.ContextDataResult.Continue;
		}

		static void Found(List<string> found, List<object> seen, Node from, object data)
		{
			if (data == null || seen.Contains(data))
				return;
			seen.Add(data);

			var source = TypeName(from) + Location(from);
			var text = new StringBuilder();
			Describe(text, data, 3, "");
			found.Add(source);
			found.Add(text.ToString());
		}

		// Data as text, a few levels deep: objects with their keys, arrays and Observables with
		// their items.
		static void Describe(StringBuilder text, object value, int depth, string indent)
		{
			if (value == null)
			{
				text.Append("null");
				return;
			}
			if (value is string)
			{
				text.Append(Quote((string)value));
				return;
			}
			if (value is bool)
			{
				text.Append((bool)value ? "true" : "false");
				return;
			}

			var isObservable = value.GetType().FullName.IndexOf("Observable") >= 0;
			var obj = value as Fuse.IObject;
			if (obj != null)
			{
				if (depth == 0)
				{
					text.Append("{…}");
					return;
				}
				text.Append("{");
				var keys = obj.Keys;
				for (var i = 0; i < keys.Length; i++)
				{
					text.Append(i > 0 ? ",\n" : "\n").Append(indent + "  " + keys[i] + ": ");
					Describe(text, obj[keys[i]], depth - 1, indent + "  ");
				}
				text.Append(keys.Length > 0 ? "\n" + indent + "}" : "}");
				return;
			}

			var array = value as Fuse.IArray;
			if (array != null)
			{
				if (isObservable)
				{
					text.Append("Observable ");
					// Most Observables hold one value.
					if (array.Length == 1)
					{
						Describe(text, array[0], depth - 1, indent);
						return;
					}
				}
				if (depth == 0)
				{
					text.Append("[" + array.Length + " items]");
					return;
				}
				text.Append("[");
				var shown = array.Length < 20 ? array.Length : 20;
				for (var i = 0; i < shown; i++)
				{
					text.Append(i > 0 ? ",\n" : "\n").Append(indent + "  ");
					Describe(text, array[i], depth - 1, indent + "  ");
				}
				if (array.Length > shown)
					text.Append(",\n" + indent + "  … " + (array.Length - shown) + " more");
				text.Append(array.Length > 0 ? "\n" + indent + "]" : "]");
				return;
			}

			text.Append(value.ToString());
		}

		// "WhileTrue MainView.ux:20", "Panel #menu MainView.ux:12": for logs.
		internal static string Describe(Node node)
		{
			var text = TypeName(node);
			var name = NameOf(node);
			if (name != null)
				text += " #" + name;
			return text + Location(node);
		}

		// " Pages/Home.ux:12", or "" when the node was not made from UX.
		static string Location(Node node)
		{
			var file = SourceFile(node);
			return file == null ? "" : " " + file + ":" + node.SourceLineNumber;
		}

		// With '/' separators, as the host names files.
		internal static string SourceFile(Node node)
		{
			return node.SourceFileName == null ? null : node.SourceFileName.Replace('\\', '/');
		}

		internal static string TypeName(Node node)
		{
			// The preview stands in for the app's App.
			if (node == Root)
				return "App";
			var name = node.GetType().FullName;
			return name.Substring(name.LastIndexOf('.') + 1);
		}

		internal static string NameOf(Node node)
		{
			var name = (string)node.Name;
			return string.IsNullOrEmpty(name) ? null : name;
		}

		internal static string Join(string path, int index)
		{
			return path.Length == 0 ? index.ToString() : path + "/" + index;
		}

		// As UX writes colors: "#rrggbb", or "#rrggbbaa" when it is not opaque.
		static string ColorText(float4 color)
		{
			var text = "#" + Hex(color.X) + Hex(color.Y) + Hex(color.Z);
			return color.W < 1 ? text + Hex(color.W) : text;
		}

		static string Hex(float channel)
		{
			const string digits = "0123456789abcdef";
			var b = (int)Math.Floor(Math.Clamp(channel, 0, 1) * 255 + 0.5f);
			return digits[b / 16].ToString() + digits[b % 16].ToString();
		}

		static string Vector(float4 v)
		{
			return Number(v.X) + ", " + Number(v.Y) + ", " + Number(v.Z) + ", " + Number(v.W);
		}

		// To one decimal, without float noise ("411.4", not "411.429993").
		internal static string Number(float value)
		{
			var tenths = (int)Math.Floor(value * 10 + 0.5f);
			var sign = tenths < 0 ? "-" : "";
			if (tenths < 0)
				tenths = -tenths;
			return sign + (tenths / 10) + (tenths % 10 != 0 ? "." + (tenths % 10) : "");
		}

		// "100", "50%", "auto"...: Size's own ToString says "(unspecified unit)".
		static string SizeText(Size size)
		{
			if (size.Unit == Unit.Auto || float.IsNaN(size.Value))
				return "auto";
			var unit = size.Unit == Unit.Percent ? "%" : size.Unit == Unit.Pixels ? "px" : "";
			return Number(size.Value) + unit;
		}

		static void Field(StringBuilder json, string name, string value, bool comma)
		{
			json.Append((comma ? "," : "") + "\"" + name + "\":" + Quote(value));
		}

		static string Hex(int value)
		{
			const string digits = "0123456789ABCDEF";
			var text = "";
			for (var shift = 12; shift >= 0; shift -= 4)
				text += digits[(value >> shift) & 15];
			return text;
		}

		internal static string Quote(string text)
		{
			var quoted = new StringBuilder("\"");
			foreach (var c in text)
			{
				if (c == '"')
					quoted.Append("\\\"");
				else if (c == '\\')
					quoted.Append("\\\\");
				else if (c == '\n')
					quoted.Append("\\n");
				else if (c == '\r')
					quoted.Append("\\r");
				else if (c == '\t')
					quoted.Append("\\t");
				// Control characters, and the line and paragraph separators JavaScript reads as line ends.
				else if (c < ' ' || c == '\u2028' || c == '\u2029')
					quoted.Append("\\u" + Hex((int)c));
				else
					quoted.Append(c);
			}
			return quoted.Append("\"").ToString();
		}
	}
}
