using Uno;
using Uno.Collections;
using Uno.Text;
using Fuse;
using Fuse.Controls;
using Fuse.Elements;

namespace Outracks.Simulator.Client
{
	using Protocol;

	// What is on screen, as an agent needs it (AppQuery.Tree "actionable"): the elements it can
	// act on or read, and waiting for the app to settle after an action, or for an element to
	// show (AppQuery.Wait).
	static class AppScreen
	{
		const int MaxItems = 400;

		// {"w","h","items":[{"path","does","type","name","label","file","line","x","y","w","h"}...],
		// with x, y, w and h the part that shows,
		// "hidden":n}: what can be tapped, typed into, scrolled, swiped, toggled or slid, and the
		// texts, as a finger can reach them; "hidden" counts those scrolled out of view.
		public static string Actionable()
		{
			var root = AppQueries.Root;
			if (root == null || AppInput.RootVisual == null)
				throw new Exception("The app is not running yet.");

			var json = new StringBuilder();
			var size = AppInput.AppSize;
			json.Append("{\"w\":" + AppQueries.Number(size.X) + ",\"h\":" + AppQueries.Number(size.Y) + ",\"items\":[");
			var state = new WalkState();
			Walk(root, "", json, state);
			json.Append("],\"hidden\":" + state.Hidden + "}");
			return json.ToString();
		}

		sealed class WalkState
		{
			public int Items;
			public int Hidden;
		}

		static void Walk(Node node, string path, StringBuilder json, WalkState state)
		{
			var visual = node as Visual;
			if (visual == null || !visual.IsVisible || state.Items >= MaxItems)
				return;

			var element = node as Element;
			var does = element != null && element.ActualSize.X > 0 && element.ActualSize.Y > 0 ? Does(element) : null;
			if (does != null)
			{
				if (AppInput.WhyNotShown(element) != null)
				{
					state.Hidden++;
					return;
				}

				// Something to tap is named by the text inside it; a list or pages are not.
				var label = AppQueries.LabelOf(element) ?? (does == "text" || does == "scroll" || does == "swipe" ? null : InnerLabel(element));
				if (does != "text" || !string.IsNullOrEmpty(label))
				{
					Item(json, state, element, path, does, label);
					// A control, or something to tap, is one item with the text inside it.
					if (does != "scroll" && does != "swipe")
						return;
				}
			}

			var index = 0;
			for (var child = visual.FirstChild<Node>(); child != null; child = child.NextSibling<Node>(), index++)
				Walk(child, AppQueries.Join(path, index), json, state);
		}

		// What a finger or a keyboard can do with it, "text" for a Text, or null.
		static string Does(Element element)
		{
			if (element is TextInputControl)
				return "type";
			if (element is ToggleControl)
				return "toggle";
			if (element is RangeControl)
				return "slide";
			if (element is ButtonBase)
				return "tap";
			if (element is ScrollViewBase)
				return "scroll";
			if (AppQueries.TypeName(element) == "PageControl")
				return "swipe";

			var gesture = Gesture(element);
			if (gesture != null)
				return gesture;
			return element is TextControl ? "text" : null;
		}

		// "tap", "swipe" or "drag" for an element with a gesture or a pointer trigger of its own
		// (Clicked="..." adds a Clicked as a child), else null.
		static string Gesture(Visual visual)
		{
			string found = null;
			for (var child = visual.FirstChild<Node>(); child != null; child = child.NextSibling<Node>())
			{
				if (child is Visual)
					continue;
				var name = child.GetType().FullName;
				if (!name.StartsWith("Fuse.Gestures."))
					continue;
				var type = name.Substring(name.LastIndexOf('.') + 1);
				if (type == "SwipeGesture")
					return "swipe";
				if (type == "Draggable")
					return "drag";
				found = "tap";
			}
			return found;
		}

		// The first text inside, for something to tap that has none of its own.
		static string InnerLabel(Visual visual)
		{
			for (var child = visual.FirstChild<Visual>(); child != null; child = child.NextSibling<Visual>())
			{
				if (!child.IsVisible)
					continue;
				var label = AppQueries.LabelOf(child) ?? InnerLabel(child);
				if (!string.IsNullOrEmpty(label))
					return label;
			}
			return null;
		}

		static void Item(StringBuilder json, WalkState state, Element element, string path, string does, string label)
		{
			if (state.Items > 0)
				json.Append(",");
			state.Items++;

			// The part that shows: inside the scroll views around it, and on screen.
			var from = AppInput.ToApp(element, float2(0));
			var to = from + element.ActualSize;
			for (var v = element.Parent; v != null; v = v.Parent)
			{
				var scrollView = v as ScrollViewBase;
				if (scrollView == null)
					continue;
				var viewFrom = AppInput.ToApp(scrollView, float2(0));
				from = Math.Max(from, viewFrom);
				to = Math.Min(to, viewFrom + scrollView.ActualSize);
			}
			from = Math.Max(from, float2(0));
			to = Math.Max(Math.Min(to, AppInput.AppSize), from);
			json.Append("{\"path\":" + AppQueries.Quote(path) + ",\"does\":\"" + does + "\",\"type\":" + AppQueries.Quote(AppQueries.TypeName(element)));
			var name = AppQueries.NameOf(element);
			if (name != null)
				json.Append(",\"name\":" + AppQueries.Quote(name));
			if (label != null)
				json.Append(",\"label\":" + AppQueries.Quote(label.Length > 60 ? label.Substring(0, 60) + "…" : label));
			var file = AppQueries.SourceFile(element);
			if (file != null)
				json.Append(",\"file\":" + AppQueries.Quote(file) + ",\"line\":" + element.SourceLineNumber);
			json.Append(",\"x\":" + AppQueries.Number(from.X) + ",\"y\":" + AppQueries.Number(from.Y)
				+ ",\"w\":" + AppQueries.Number(to.X - from.X) + ",\"h\":" + AppQueries.Number(to.Y - from.Y) + "}");
		}

		// Argument: an element, as AppQueries.Find takes it, then lines of name=value: gone=true
		// to wait for it to go instead, seconds=<how long at most> (default 5). Without an
		// element, waits for the app to settle.
		public static void Wait(int id, string argument)
		{
			var lines = argument.Split('\n');
			var target = lines[0].Trim();
			var gone = false;
			var seconds = 5.0f;
			for (var i = 1; i < lines.Length; i++)
			{
				var line = lines[i].Trim();
				if (line == "gone=true")
					gone = true;
				else if (line.StartsWith("seconds="))
				{
					float value;
					var isNumber = float.TryParse(line.Substring(8), out value);
					if (isNumber)
						seconds = Math.Max(0.1f, value);
				}
			}

			if (target.Length == 0)
				new Settle(new TextAnswer(id, "Waited"), 0, seconds).Start();
			else
				new WaitFor(id, target, gone, seconds).Start();
		}

		// Until the element shows (or is gone), a frame at a time.
		sealed class WaitFor
		{
			readonly int _id;
			readonly string _target;
			readonly bool _gone;
			readonly double _seconds;
			readonly Action _update;
			double _start;
			bool _done;

			public WaitFor(int id, string target, bool gone, double seconds)
			{
				_id = id;
				_target = target;
				_gone = gone;
				_seconds = seconds;
				_update = Update;
			}

			public void Start()
			{
				_start = Time.FrameTime;
				UpdateManager.AddAction(_update);
			}

			void Update()
			{
				if (_done)
					return;
				var waited = Time.FrameTime - _start;
				string found;
				var shows = Shows(out found);
				if (shows != _gone)
				{
					Finish();
					AppQueries.Send(_id, true, (_gone ? _target + " is gone" : found + " shows")
						+ " after " + Seconds(waited) + ".");
					return;
				}
				if (waited < _seconds)
					return;
				Finish();
				AppQueries.Send(_id, false, (_gone ? _target + " still shows" : "Nothing shows " + _target)
					+ " after " + Seconds(waited) + ".");
			}

			// Whether the target is on screen where a finger can reach it; a label that several
			// elements show counts.
			bool Shows(out string found)
			{
				found = null;
				string path;
				string error;
				var node = AppQueries.Find(_target, out path, out error);
				if (node == null)
				{
					if (error != null && error.IndexOf(" elements show ") > 0)
					{
						found = _target;
						return true;
					}
					return false;
				}
				var element = node as Element;
				if (element == null || !element.IsVisible || element.ActualSize.X <= 0 || AppInput.WhyNotShown(element) != null)
					return false;
				found = AppQueries.Describe(element);
				return true;
			}

			void Finish()
			{
				_done = true;
				UpdateManager.RemoveAction(_update);
			}
		}

		internal static string Seconds(double seconds)
		{
			return AppQueries.Number((float)seconds) + " s";
		}

		// Told when the app has settled, with how long that took, e.g. " (settled after 0.4 s)".
		internal interface ISettled
		{
			void Settled(string note);
		}

		internal sealed class TextAnswer : ISettled
		{
			readonly int _id;
			readonly string _text;

			public TextAnswer(int id, string text)
			{
				_id = id;
				_text = text;
			}

			public void Settled(string note)
			{
				AppQueries.Send(_id, true, _text + note);
			}
		}

		// Until nothing on screen has moved, resized, faded or changed its text for a few frames,
		// after at least min seconds (what an action sets off may go through JavaScript and back
		// before anything changes), and at most max.
		internal sealed class Settle
		{
			const int StableFrames = 5;

			readonly ISettled _then;
			readonly double _min;
			readonly double _max;
			readonly Action _update;
			double _start;
			long _last;
			int _stable;
			bool _done;

			public Settle(ISettled then, double min, double max)
			{
				_then = then;
				_min = min;
				_max = max;
				_update = Update;
			}

			public void Start()
			{
				_start = Time.FrameTime;
				_last = Signature();
				UpdateManager.AddAction(_update);
			}

			void Update()
			{
				if (_done)
					return;
				var signature = Signature();
				_stable = signature == _last ? _stable + 1 : 0;
				_last = signature;

				var waited = Time.FrameTime - _start;
				var settled = _stable >= StableFrames && waited >= _min;
				if (!settled && waited < _max)
					return;

				_done = true;
				UpdateManager.RemoveAction(_update);
				_then.Settled(settled
					? " (settled after " + Seconds(waited) + ")"
					: " (still changing after " + Seconds(waited) + ", e.g. an animation that loops; ask for a screenshot to see it)");
			}
		}

		// A number that changes when anything on screen moves, resizes, fades, scrolls, shows or
		// hides, or changes its text.
		static long Signature()
		{
			var root = AppInput.RootVisual;
			var count = 0;
			if (root == null)
				return 0;
			return Signature(root, 17, ref count);
		}

		const long Prime = 2147483647;

		static long Signature(Visual visual, long hash, ref int count)
		{
			if (count++ > 4000)
				return hash;
			hash = Mix(hash, visual.IsVisible ? 1 : 2);
			if (!visual.IsVisible)
				return hash;

			var t = visual.LocalTransform;
			hash = Mix(hash, Quantize(t.M41));
			hash = Mix(hash, Quantize(t.M42));
			hash = Mix(hash, Quantize(t.M11 * 100));
			hash = Mix(hash, Quantize(t.M22 * 100));
			var element = visual as Element;
			if (element != null)
			{
				hash = Mix(hash, Quantize(element.ActualSize.X));
				hash = Mix(hash, Quantize(element.ActualSize.Y));
				hash = Mix(hash, Quantize(element.Opacity * 100));
			}
			var scrollView = visual as ScrollViewBase;
			if (scrollView != null)
			{
				hash = Mix(hash, Quantize(scrollView.ScrollPosition.X));
				hash = Mix(hash, Quantize(scrollView.ScrollPosition.Y));
			}
			var label = AppQueries.LabelOf(visual);
			if (label != null)
				hash = Mix(hash, label.GetHashCode());

			for (var child = visual.FirstChild<Visual>(); child != null; child = child.NextSibling<Visual>())
				hash = Signature(child, hash, ref count);
			return hash;
		}

		static long Mix(long hash, long value)
		{
			return (hash * 31 + value) % Prime;
		}

		// To half a point, so float noise does not count as a change.
		static long Quantize(float value)
		{
			return (long)Math.Floor(value * 2);
		}
	}
}
