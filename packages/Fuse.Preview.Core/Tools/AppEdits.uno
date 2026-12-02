using Uno;
using Uno.Collections;
using Uno.UX;
using Fuse;
using Fuse.Controls;
using Fuse.Elements;

namespace Outracks.Simulator.Client
{
	using Protocol;

	// Changes a property of an element in the running app (AppQuery.Set), for trying values out
	// from the dashboard's inspector. Values are written as in UX ("10, 5", "#f80", "50%",
	// "Center"). The change lasts until the app reloads, and a binding or an animation of the
	// property may set it again.
	static class AppEdits
	{
		// Argument: the element's path, the property's name and the value, a line each. The
		// element is described again once the change has been laid out, as Inspect does.
		public static void Answer(AppQuery query)
		{
			// The value is the rest, which may have lines of its own (a text's Value).
			var argument = query.Argument;
			var first = argument.IndexOf('\n');
			var second = first < 0 ? -1 : argument.IndexOf('\n', first + 1);
			if (second < 0)
			{
				AppQueries.Send(query.Id, false, "Expected the element's path, the property's name and the value, one per line.");
				return;
			}
			var target = argument.Substring(0, first);
			var name = argument.Substring(first + 1, second - first - 1);
			var value = argument.Substring(second + 1);
			string path;
			var node = AppQueries.Find(target, out path);
			if (node == null)
			{
				AppQueries.Send(query.Id, false, "There is no element at " + target + "; the tree may have changed.");
				return;
			}
			var error = Set(node, name, name == "Value" ? value : value.Trim());
			if (error != null)
			{
				AppQueries.Send(query.Id, false, error);
				return;
			}
			UpdateManager.PerformNextFrame(new Described(query.Id, path).Send);
		}

		sealed class Described
		{
			readonly int _id;
			readonly string _path;

			public Described(int id, string path)
			{
				_id = id;
				_path = path;
			}

			public void Send()
			{
				AppQueries.Answer(new AppQuery(_id, AppQuery.Inspect, _path));
			}
		}

		// Null when it is set; otherwise why not.
		static string Set(Node node, string name, string value)
		{
			var element = node as Element;
			var visual = node as Visual;
			var text = node as TextControl;
			var panel = node as Panel;
			var shape = node as Shape;
			var rectangle = node as Rectangle;

			if (element != null)
			{
				if (name == "Width" || name == "Height" || name == "MinWidth" || name == "MinHeight" || name == "MaxWidth" || name == "MaxHeight")
				{
					Size size;
					if (!ParseSize(value, out size)) return Wrong(value, "a size, e.g. 100, 50% or auto");
					if (name == "Width") element.Width = size;
					else if (name == "Height") element.Height = size;
					else if (name == "MinWidth") element.MinWidth = size;
					else if (name == "MinHeight") element.MinHeight = size;
					else if (name == "MaxWidth") element.MaxWidth = size;
					else element.MaxHeight = size;
					return null;
				}
				if (name == "Margin" || name == "Padding")
				{
					float4 sides;
					if (!ParseSides(value, out sides)) return Wrong(value, "one number for all sides, two (horizontal, vertical) or four (left, top, right, bottom)");
					if (name == "Margin") element.Margin = sides;
					else element.Padding = sides;
					return null;
				}
				if (name == "Opacity")
				{
					float opacity;
					if (!float.TryParse(value, out opacity)) return Wrong(value, "a number from 0 to 1");
					element.Opacity = opacity;
					return null;
				}
				if (name == "ClipToBounds")
				{
					bool clip;
					if (!ParseBool(value, out clip)) return Wrong(value, "true or false");
					element.ClipToBounds = clip;
					return null;
				}
				if (name == "Alignment")
				{
					foreach (var a in Alignments)
						if (Same(AppQueries.AlignmentText(a), value)) { element.Alignment = a; return null; }
					return Wrong(value, "an alignment, e.g. Center, TopLeft or HorizontalCenter");
				}
				if (name == "Visibility")
				{
					if (Same(value, "Visible")) element.Visibility = Visibility.Visible;
					else if (Same(value, "Hidden")) element.Visibility = Visibility.Hidden;
					else if (Same(value, "Collapsed")) element.Visibility = Visibility.Collapsed;
					else return Wrong(value, "Visible, Hidden or Collapsed");
					return null;
				}
				if (name == "HitTestMode")
				{
					foreach (var m in HitTestModes)
						if (Same(AppQueries.HitTestText(m), value)) { element.HitTestMode = m; return null; }
					return Wrong(value, "None, LocalVisual, LocalBounds, Children, LocalVisualAndChildren or LocalBoundsAndChildren");
				}
			}
			if (visual != null)
			{
				if (name == "IsEnabled")
				{
					bool enabled;
					if (!ParseBool(value, out enabled)) return Wrong(value, "true or false");
					visual.IsEnabled = enabled;
					return null;
				}
				if (name == "Layer")
				{
					if (Same(value, "Layout")) visual.Layer = Layer.Layout;
					else if (Same(value, "Background")) visual.Layer = Layer.Background;
					else if (Same(value, "Overlay")) visual.Layer = Layer.Overlay;
					else if (Same(value, "Underlay")) visual.Layer = Layer.Underlay;
					else return Wrong(value, "Layout, Background, Overlay or Underlay");
					return null;
				}
			}
			if (text != null)
			{
				if (name == "Value")
				{
					text.Value = value;
					return null;
				}
				if (name == "FontSize")
				{
					float fontSize;
					if (!float.TryParse(value, out fontSize) || fontSize <= 0) return Wrong(value, "a size in points");
					text.FontSize = fontSize;
					return null;
				}
				if (name == "TextWrapping")
				{
					if (Same(value, "Wrap")) text.TextWrapping = TextWrapping.Wrap;
					else if (Same(value, "NoWrap")) text.TextWrapping = TextWrapping.NoWrap;
					else return Wrong(value, "Wrap or NoWrap");
					return null;
				}
				if (name == "TextAlignment")
				{
					if (Same(value, "Left")) text.TextAlignment = TextAlignment.Left;
					else if (Same(value, "Center")) text.TextAlignment = TextAlignment.Center;
					else if (Same(value, "Right")) text.TextAlignment = TextAlignment.Right;
					else return Wrong(value, "Left, Center or Right");
					return null;
				}
			}
			if (name == "Color" && (text != null || panel != null || shape != null))
			{
				float4 color;
				if (!ParseColor(value, out color)) return Wrong(value, "a color, e.g. #f80, #ff8800cc or 1, 0.5, 0, 1");
				if (text != null) text.Color = color;
				else if (panel != null) panel.Color = color;
				else shape.Color = color;
				return null;
			}
			if (name == "CornerRadius" && rectangle != null)
			{
				float4 radius;
				if (!ParseSides(value, out radius)) return Wrong(value, "one radius, or four (top left, top right, bottom right, bottom left)");
				rectangle.CornerRadius = radius;
				return null;
			}
			return name + " cannot be changed from here.";
		}

		static readonly Alignment[] Alignments = new Alignment[]
		{
			Alignment.Default, Alignment.Left, Alignment.HorizontalCenter, Alignment.Right, Alignment.Top,
			Alignment.VerticalCenter, Alignment.Bottom, Alignment.TopLeft, Alignment.TopCenter, Alignment.TopRight,
			Alignment.CenterLeft, Alignment.Center, Alignment.CenterRight, Alignment.BottomLeft, Alignment.BottomCenter,
			Alignment.BottomRight,
		};

		static readonly HitTestMode[] HitTestModes = new HitTestMode[]
		{
			HitTestMode.None, HitTestMode.LocalVisual, HitTestMode.LocalBounds, HitTestMode.Children,
			HitTestMode.LocalVisualAndChildren, HitTestMode.LocalBoundsAndChildren,
		};

		static string Wrong(string value, string expected)
		{
			return "\"" + value + "\" is not " + expected + ".";
		}

		static bool Same(string a, string b)
		{
			return a.ToLower() == b.ToLower();
		}

		static bool ParseBool(string value, out bool result)
		{
			result = Same(value, "true");
			return result || Same(value, "false");
		}

		// "100", "100pt", "120px", "50%" or "auto".
		static bool ParseSize(string value, out Size size)
		{
			size = new Size(0, Unit.Auto);
			if (value == "" || Same(value, "auto"))
				return true;
			var unit = Unit.Unspecified;
			var number = value;
			if (value.EndsWith("%")) { unit = Unit.Percent; number = value.Substring(0, value.Length - 1); }
			else if (value.EndsWith("px")) { unit = Unit.Pixels; number = value.Substring(0, value.Length - 2); }
			else if (value.EndsWith("pt")) { unit = Unit.Points; number = value.Substring(0, value.Length - 2); }
			float f;
			if (!float.TryParse(number.Trim(), out f))
				return false;
			size = new Size(f, unit);
			return true;
		}

		// As UX writes sides: "8" for all, "8, 4" for horizontal and vertical, or "l, t, r, b".
		static bool ParseSides(string value, out float4 sides)
		{
			sides = float4(0);
			List<float> n;
			if (!ParseNumbers(value, out n))
				return false;
			if (n.Count == 1)
				sides = float4(n[0]);
			else if (n.Count == 2)
				sides = float4(n[0], n[1], n[0], n[1]);
			else if (n.Count == 4)
				sides = float4(n[0], n[1], n[2], n[3]);
			else
				return false;
			return true;
		}

		// "#rgb", "#rgba", "#rrggbb", "#rrggbbaa", or three or four numbers from 0 to 1.
		static bool ParseColor(string value, out float4 color)
		{
			if (value.StartsWith("#"))
				return Color.TryParse(value, out color);
			color = float4(0);
			List<float> n;
			if (!ParseNumbers(value, out n))
				return false;
			if (n.Count == 3)
				color = float4(n[0], n[1], n[2], 1);
			else if (n.Count == 4)
				color = float4(n[0], n[1], n[2], n[3]);
			else
				return false;
			return true;
		}

		static bool ParseNumbers(string value, out List<float> numbers)
		{
			numbers = new List<float>();
			foreach (var part in value.Split(','))
			{
				float f;
				if (!float.TryParse(part.Trim(), out f))
					return false;
				numbers.Add(f);
			}
			return true;
		}
	}
}
