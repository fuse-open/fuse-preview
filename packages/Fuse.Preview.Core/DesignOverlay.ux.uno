using Uno;
using Uno.Collections;
using Fuse;
using Fuse.Controls;
using Fuse.Drawing;
using Fuse.Elements;
using Fuse.Gestures;
using Outracks.Simulator.Client;

namespace Outracks.Simulator
{
	// Outlines every element on screen that was made from the highlighted UX line, e.g. each
	// item of an Each, or each use of a ux:Class. The elements are found anew every frame, so
	// the outlines follow layout and animation, and survive the app reloading its UX. Nodes
	// that are not elements (triggers, JavaScript...) outline the element they are in.
	public partial class DesignOverlay
	{
		const int MaxOutlines = 100;
		const float LabelHeight = 16;

		static readonly float4 OutlineColor = float4(0.231f, 0.51f, 0.965f, 1);
		static readonly float4 FillColor = float4(0.231f, 0.51f, 0.965f, 0.15f);

		string _file;
		int _line;
		string _name;
		int _classEndLine;
		bool _updating;

		// The elements to outline, and for each whether it is the highlighted element itself,
		// which gets the name the host sent, or the element a trigger or the like is in.
		readonly List<Element> _found = new List<Element>();
		readonly List<bool> _named = new List<bool>();
		readonly List<Outline> _outlines = new List<Outline>();

		// file is the elements' SourceFileName as the host sends it (see IsHighlightedFile); null
		// clears the highlight. name is the element as written in the UX, and classEndLine,
		// when the line starts a ux:Class, the line its definition ends on.
		public void SetHighlight(string file, int line, string name, int classEndLine)
		{
			_file = string.IsNullOrEmpty(file) ? null : file.Replace('\\', '/');
			_line = line;
			_name = string.IsNullOrEmpty(name) ? null : name;
			_classEndLine = classEndLine;
			if (_file == null)
				HideOutlinesFrom(0);
			UpdateListening();
		}

		// Called with the SourceFileName and line of the element tapped.
		public Action<string, int> Selected;

		protected override void OnRooted()
		{
			base.OnRooted();
			Tapped.AddHandler(TouchCatcher, OnTapped);
			UpdateListening();
		}

		protected override void OnUnrooted()
		{
			Tapped.RemoveHandler(TouchCatcher, OnTapped);
			StopListening();
			// Outlines of an app tree that is being replaced must not show when the overlay is back.
			HideOutlinesFrom(0);
			base.OnUnrooted();
		}

		// Rooting is only completed after OnRooted returns, so this checks that it has started.
		void UpdateListening()
		{
			if (IsRootingStarted && _file != null)
			{
				if (!_updating)
				{
					UpdateManager.AddAction(OnFrame);
					_updating = true;
				}
			}
			else
				StopListening();
		}

		void StopListening()
		{
			if (_updating)
			{
				UpdateManager.RemoveAction(OnFrame);
				_updating = false;
			}
		}

		void OnFrame()
		{
			_found.Clear();
			_named.Clear();
			if (Context.App != null)
				Collect(Context.App);

			var shown = 0;
			for (var i = 0; i < _found.Count && shown < MaxOutlines; ++i)
			{
				float4 rect;
				if (TryGetRect(_found[i], out rect))
				{
					OutlineAt(shown).Show(Describe(_found[i], _named[i] ? _name : null), rect, Highlights.ActualSize.X);
					shown++;
				}
			}
			HideOutlinesFrom(shown);

			// The elements keep the whole app tree alive, also after it is replaced.
			_found.Clear();
			_named.Clear();
		}

		void OnTapped(object sender, TappedArgs args)
		{
			if (Context.App == null || Selected == null)
				return;

			Element smallest = null;
			var smallestArea = 0.0f;
			ElementAt(Context.App, args.WindowPoint, ref smallest, ref smallestArea);
			if (smallest != null)
				Selected(smallest.SourceFileName, smallest.SourceLineNumber);
		}

		// The smallest element under the point that was made from the UX; of those as small, the
		// front-most (searched front to back, as Fuse hit tests). The smallest, as an element
		// often covers others without drawing over them, e.g. a Text stretched across a card
		// over the card's icon. Elements made by controls themselves (a Button's text) are not
		// from the UX, so the control is. Any element counts, also one that takes no touches;
		// hidden and fully transparent ones and their children do not.
		static void ElementAt(Visual visual, float2 windowPoint, ref Element smallest, ref float smallestArea)
		{
			if (!visual.IsVisible)
				return;
			var element = visual as Element;
			if (element != null && element.Opacity <= 0)
				return;

			for (var i = visual.VisualChildCount - 1; i >= 0; --i)
				ElementAt(visual.GetZOrderChild(i), windowPoint, ref smallest, ref smallestArea);

			if (element == null || element.SourceFileName == null || element.SourceLineNumber <= 0)
				return;

			var size = element.ActualSize;
			var area = size.X * size.Y;
			if (area > 0 && (smallest == null || area < smallestArea)
				&& element.IsPointInside(element.WindowToLocal(windowPoint)))
			{
				smallest = element;
				smallestArea = area;
			}
		}

		// Hidden subtrees are skipped: nothing in them is on screen.
		void Collect(Node node)
		{
			if (node.SourceLineNumber == _line && IsHighlightedFile(node.SourceFileName))
			{
				if (node is Element)
					Found((Element)node, true);
				else
					Found(NearestElement(node.Parent), false);
			}

			var visual = node as Visual;
			if (visual == null || !visual.IsVisible)
				return;

			if (_classEndLine > _line && node is Element && IsClassInstance(visual))
				Found((Element)node, true);

			for (var child = visual.FirstChild<Node>(); child != null; child = child.NextSibling<Node>())
				Collect(child);
		}

		void Found(Element element, bool named)
		{
			if (element == null || _found.Contains(element))
				return;
			_found.Add(element);
			_named.Add(named);
		}

		// An instance of the highlighted ux:Class carries the line it is used on, not the class's
		// own, but its children come from the class's lines.
		bool IsClassInstance(Visual visual)
		{
			if (IsInClass(visual))
				return false;

			for (var child = visual.FirstChild<Node>(); child != null; child = child.NextSibling<Node>())
				if (IsInClass(child))
					return true;
			return false;
		}

		bool IsInClass(Node node)
		{
			return node.SourceLineNumber > _line && node.SourceLineNumber <= _classEndLine
				&& IsHighlightedFile(node.SourceFileName);
		}

		static Element NearestElement(Visual visual)
		{
			while (visual != null && !(visual is Element))
				visual = visual.Parent;
			return (Element)visual;
		}

		// The host sends the file's name exactly as the UX compiler gave it to the elements: its
		// path after the project directory, with '/' separators.
		bool IsHighlightedFile(string sourceFile)
		{
			return sourceFile != null && sourceFile.Replace('\\', '/') == _file;
		}

		// The axis-aligned box around the element's corners, in this overlay's coordinates
		// (x, y, width, height); false when it is not on screen.
		bool TryGetRect(Element element, out float4 rect)
		{
			rect = float4(0);
			var size = element.ActualSize;
			if (!element.IsVisible || size.X <= 0 || size.Y <= 0)
				return false;

			var toWorld = element.WorldTransform;
			var toOverlay = Highlights.WorldTransformInverse;

			var a = ToOverlay(float2(0, 0), toWorld, toOverlay);
			var b = ToOverlay(float2(size.X, 0), toWorld, toOverlay);
			var c = ToOverlay(float2(0, size.Y), toWorld, toOverlay);
			var d = ToOverlay(size, toWorld, toOverlay);

			var min = Math.Min(Math.Min(a, b), Math.Min(c, d));
			var max = Math.Max(Math.Max(a, b), Math.Max(c, d));
			// A transform that flattens the element, e.g. scaled to 0 on one axis.
			if (!IsFinite(min) || !IsFinite(max))
				return false;

			// Off screen, e.g. Each items scrolled away; they must not use up MaxOutlines.
			var bounds = Highlights.ActualSize;
			if (max.X <= 0 || max.Y <= 0 || min.X >= bounds.X || min.Y >= bounds.Y)
				return false;

			// Only the part on screen: the outline is placed by its margin, and layout takes a
			// margin past the screen's edge as a negative size.
			min = Math.Max(min, float2(0));
			max = Math.Min(max, bounds);

			if (max.X - min.X < 1 || max.Y - min.Y < 1)
				return false;

			rect = float4(min.X, min.Y, max.X - min.X, max.Y - min.Y);
			return true;
		}

		static bool IsFinite(float2 v)
		{
			return !Float.IsNaN(v.X) && !Float.IsNaN(v.Y) && !Float.IsInfinity(v.X) && !Float.IsInfinity(v.Y);
		}

		static float2 ToOverlay(float2 point, float4x4 toWorld, float4x4 toOverlay)
		{
			return Vector.TransformCoordinate(Vector.TransformCoordinate(point, toWorld), toOverlay);
		}

		// "Panel 320×56": the element as written in the UX when known, as the preview creates a
		// ux:Class as its base type, otherwise the type without its namespace; then its size.
		static string Describe(Element element, string written)
		{
			var type = element.GetType().FullName;
			var name = written ?? type.Substring(type.LastIndexOf('.') + 1);
			var size = element.ActualSize;
			return name + " " + (int)Math.Floor(size.X + 0.5f) + "×" + (int)Math.Floor(size.Y + 0.5f);
		}

		Outline OutlineAt(int index)
		{
			while (_outlines.Count <= index)
				_outlines.Add(new Outline(Highlights));
			return _outlines[index];
		}

		void HideOutlinesFrom(int index)
		{
			for (var i = index; i < _outlines.Count; ++i)
				_outlines[i].Hide();
		}

		// A rectangle and its label, kept and moved from frame to frame rather than recreated.
		sealed class Outline
		{
			readonly Rectangle _frame;
			readonly Panel _label;
			readonly Text _text;
			float4 _rect;
			float _width;
			bool _shown;

			public Outline(Panel parent)
			{
				_frame = new Rectangle();
				_frame.Alignment = Fuse.Elements.Alignment.TopLeft;
				_frame.HitTestMode = Fuse.Elements.HitTestMode.None;
				_frame.Color = FillColor;
				// iOS draws only centred strokes.
				var stroke = new Stroke(new SolidColor(OutlineColor), 2);
				stroke.Alignment = StrokeAlignment.Center;
				_frame.Stroke = stroke;
				_frame.Visibility = Fuse.Elements.Visibility.Collapsed;

				_text = new Text();
				_text.FontSize = 11;
				_text.Color = float4(1);
				_text.Alignment = Fuse.Elements.Alignment.CenterLeft;

				_label = new Panel();
				_label.Alignment = Fuse.Elements.Alignment.TopLeft;
				_label.HitTestMode = Fuse.Elements.HitTestMode.None;
				_label.Height = LabelHeight;
				_label.Padding = float4(4, 0, 4, 0);
				_label.Color = OutlineColor;
				_label.Visibility = Fuse.Elements.Visibility.Collapsed;
				_label.Children.Add(_text);

				// The first child is in front, so labels go first, over every outline.
				parent.Children.Insert(0, _label);
				parent.Children.Add(_frame);
			}

			public void Show(string description, float4 rect, float width)
			{
				_text.Value = description;

				if (!_shown || rect != _rect || width != _width)
				{
					_width = width;
					_rect = rect;
					_frame.Margin = float4(rect.X, rect.Y, 0, 0);
					_frame.Width = rect.Z;
					_frame.Height = rect.W;

					// Above the outline, or just inside it where there is no room above. On the
					// right half it hangs from the outline's right edge, so it is not cut off.
					var labelY = rect.Y >= LabelHeight ? rect.Y - LabelHeight : rect.Y;
					if (rect.X + rect.Z / 2 > width / 2)
					{
						_label.Alignment = Fuse.Elements.Alignment.TopRight;
						_label.Margin = float4(0, labelY, Math.Max(0, width - rect.X - rect.Z), 0);
					}
					else
					{
						_label.Alignment = Fuse.Elements.Alignment.TopLeft;
						_label.Margin = float4(rect.X, labelY, 0, 0);
					}
				}

				if (!_shown)
				{
					_frame.Visibility = Fuse.Elements.Visibility.Visible;
					_label.Visibility = Fuse.Elements.Visibility.Visible;
					_shown = true;
				}
			}

			public void Hide()
			{
				if (!_shown)
					return;
				_frame.Visibility = Fuse.Elements.Visibility.Collapsed;
				_label.Visibility = Fuse.Elements.Visibility.Collapsed;
				_shown = false;
			}
		}
	}
}
