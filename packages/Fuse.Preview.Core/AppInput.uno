using Uno;
using Uno.Collections;
using Uno.Compiler.ExportTargetInterop;
using Fuse;
using Fuse.Controls;
using Fuse.Elements;
using Fuse.Input;

namespace Outracks.Simulator.Client
{
	using Protocol;

	// Taps, swipes, scrolling, typing and screenshots, for tools that drive the app (AppQuery),
	// such as an AI agent through 'fuse-preview mcp'. Taps and swipes go through Fuse's pointer
	// events as a finger's do, so Clicked, Tapped, LongPressed, WhilePressed, SwipeGesture and
	// PageControl respond to them; native widgets that handle touches themselves (a TextInput's
	// text field, a native ScrollView) do not see them, which is why scrolling and typing set
	// the ScrollView's position and the TextInput's value instead.
	// Points are in the app's coordinates, which are the screenshot's pixels.
	static class AppInput
	{
		// Fingers count from 0; these use their own pointer so they do not end a real touch.
		const int TapPointIndex = 9;

		// Argument: where, as a point ("x,y") or an element (as AppQueries.Find takes it), then
		// lines of name=value: hold=<seconds> to press that long (a long press).
		public static void Tap(int id, string argument)
		{
			var options = new Options(argument);
			var root = TouchableRoot(id);
			if (root == null)
				return;

			float2 point;
			string error;
			if (!TryGetPoint(options.Target, out point, out error))
			{
				AppQueries.Send(id, false, error);
				return;
			}

			var hold = options.Number("hold", 0.05f);
			new Gesture(id, root, point, point, hold, 0, hold >= 0.4f ? "Long-pressed" : "Tapped").Start();
		}

		// Argument: where the finger starts, as for Tap ("" for the middle of the app), then
		// lines of name=value: direction=up|down|left|right, the way the finger moves;
		// distance=<points> (default half the app's width or height); seconds=<how long it takes>.
		public static void Swipe(int id, string argument)
		{
			var options = new Options(argument);
			var root = TouchableRoot(id);
			if (root == null)
				return;

			string error;
			float2 way;
			if (!TryGetDirection(options, out way, out error))
			{
				AppQueries.Send(id, false, error ?? "swipe needs a direction: up, down, left or right.");
				return;
			}

			var size = AppSize;
			float2 from;
			if (options.Target.Length == 0)
				from = size / 2;
			else if (!TryGetPoint(options.Target, out from, out error))
			{
				AppQueries.Send(id, false, error);
				return;
			}

			var distance = options.Number("distance", Math.Abs(way.X) > 0 ? size.X / 2 : size.Y / 2);
			var to = Math.Clamp(from + way * distance, float2(1), size - float2(1));
			var seconds = options.Number("seconds", 0.25f);
			new Gesture(id, root, from, to, 0.02f, Math.Max(seconds, 0.05f), "Swiped " + options.Get("direction") + " from").Start();
		}

		// Argument: an element ("" for the first ScrollView on screen), then lines of name=value:
		// direction=up|down|left|right to scroll that way, by amount=<points> (default most of
		// the ScrollView); or no direction, to scroll the ScrollView the element is in until the
		// element is in its middle. Sets the ScrollView's position, as its native one ignores
		// pretend touches.
		public static void Scroll(int id, string argument)
		{
			var options = new Options(argument);
			if (RootVisual == null)
			{
				AppQueries.Send(id, false, "The app is not running yet.");
				return;
			}

			Node node = null;
			string path;
			string error;
			if (options.Target.Length > 0)
			{
				node = AppQueries.Find(options.Target, out path, out error);
				if (node == null)
				{
					AppQueries.Send(id, false, error);
					return;
				}
			}

			ScrollViewBase scrollView;
			string what;
			if (options.Get("direction") == null)
			{
				var visual = node as Visual;
				if (visual == null)
				{
					AppQueries.Send(id, false, "scroll needs an element to bring into view, or a direction.");
					return;
				}
				scrollView = Enclosing(visual.Parent);
				if (scrollView == null)
				{
					AppQueries.Send(id, false, AppQueries.Describe(visual) + " is not in a ScrollView.");
					return;
				}
				scrollView.Goto(scrollView.GetVisualScrollPosition(visual));
				what = "Scrolled " + AppQueries.Describe(scrollView) + " to " + AppQueries.Describe(visual);
			}
			else
			{
				float2 way;
				if (!TryGetDirection(options, out way, out error))
				{
					AppQueries.Send(id, false, error);
					return;
				}
				scrollView = node as ScrollViewBase ?? Enclosing(node as Visual) ?? FirstScrollView(RootVisual);
				if (scrollView == null)
				{
					AppQueries.Send(id, false, node == null
						? "There is no ScrollView on screen."
						: AppQueries.Describe(node) + " is not in a ScrollView.");
					return;
				}
				var page = scrollView.ActualSize * 0.8f;
				var amount = options.Number("amount", Math.Abs(way.X) > 0 ? page.X : page.Y);
				scrollView.Goto(scrollView.ScrollPosition + way * amount);
				what = "Scrolled " + AppQueries.Describe(scrollView) + " " + options.Get("direction");
			}
			new AppScreen.Settle(new ScrollAnswer(id, scrollView, what), 0.1, 3).Start();
		}

		sealed class ScrollAnswer : AppScreen.ISettled
		{
			readonly int _id;
			readonly ScrollViewBase _scrollView;
			readonly string _what;

			public ScrollAnswer(int id, ScrollViewBase scrollView, string what)
			{
				_id = id;
				_scrollView = scrollView;
				_what = what;
			}

			public void Settled(string note)
			{
				var at = _scrollView.ScrollPosition;
				var min = _scrollView.MinScroll;
				var max = _scrollView.MaxScroll;
				AppQueries.Send(_id, true, _what + "; it is at " + Point(at) + ", and scrolls from "
					+ Point(min) + " to " + Point(max) + note + ".");
			}
		}

		static ScrollViewBase Enclosing(Visual visual)
		{
			for (var v = visual; v != null; v = v.Parent)
			{
				var scrollView = v as ScrollViewBase;
				if (scrollView != null)
					return scrollView;
			}
			return null;
		}

		static ScrollViewBase FirstScrollView(Visual visual)
		{
			if (visual == null || !visual.IsVisible)
				return null;
			var scrollView = visual as ScrollViewBase;
			if (scrollView != null)
				return scrollView;
			for (var child = visual.FirstChild<Visual>(); child != null; child = child.NextSibling<Visual>())
			{
				var found = FirstScrollView(child);
				if (found != null)
					return found;
			}
			return null;
		}

		// direction=up|down|left|right as a unit vector, y down as on screen.
		static bool TryGetDirection(Options options, out float2 way, out string error)
		{
			way = float2(0);
			error = null;
			var direction = options.Get("direction");
			if (direction == "up")
				way = float2(0, -1);
			else if (direction == "down")
				way = float2(0, 1);
			else if (direction == "left")
				way = float2(-1, 0);
			else if (direction == "right")
				way = float2(1, 0);
			else
			{
				if (direction != null)
					error = "'" + direction + "' is not a direction; use up, down, left or right.";
				return false;
			}
			return true;
		}

		// The root, if the app takes touches now; else says why not and returns null.
		static Visual TouchableRoot(int id)
		{
			var root = RootVisual;
			if (root == null)
			{
				AppQueries.Send(id, false, "The app is not running yet.");
				return null;
			}
			if (Application.Instance.DesignMode)
			{
				AppQueries.Send(id, false, "Design mode is on, so the app takes no touches; turn it off first.");
				return null;
			}
			return root;
		}

		// A finger pressed at from, held for hold seconds, moved to to over seconds, and lifted,
		// a frame at a time.
		sealed class Gesture
		{
			readonly int _id;
			readonly Visual _root;
			readonly float2 _from;
			readonly float2 _to;
			readonly double _hold;
			readonly double _seconds;
			readonly string _verb;
			readonly Action _update;
			Visual _pressed;
			float2 _last;
			double _start;
			bool _done;

			public Gesture(int id, Visual root, float2 from, float2 to, double hold, double seconds, string verb)
			{
				_id = id;
				_root = root;
				_from = from;
				_to = to;
				_hold = hold;
				_seconds = seconds;
				_verb = verb;
				_update = Update;
			}

			public void Start()
			{
				_pressed = HitAt(_root, _from);
				if (_pressed == null)
				{
					AppQueries.Send(_id, false, "Nothing at " + Point(_from) + " takes touches.");
					return;
				}
				Pointer.EventResponder.OnPointerPressed(new PointerPressedArgs(NewData(_from), _pressed));
				_last = _from;
				_start = Time.FrameTime;
				UpdateManager.AddAction(_update);
			}

			void Update()
			{
				if (_done)
					return;
				try
				{
					var elapsed = Time.FrameTime - _start;
					if (elapsed < _hold)
						return;
					var t = _seconds > 0 ? Math.Min(1.0, (elapsed - _hold) / _seconds) : 1.0;
					var point = _from + (_to - _from) * (float)t;
					// What is under the finger now, as for a real one, unless the press removed it.
					var target = HitAt(_root, point) ?? _pressed;
					if (point != _last)
					{
						Pointer.EventResponder.OnPointerMoved(new PointerMovedArgs(NewData(point), target));
						_last = point;
					}
					if (t < 1.0)
						return;

					Finish();
					Pointer.EventResponder.OnPointerReleased(new PointerReleasedArgs(NewData(point), target));
				}
				catch (Exception e)
				{
					Finish();
					AppQueries.Send(_id, false, e.Message);
					return;
				}
				AnswerWhenSettled(_id, _verb + " " + AppQueries.Describe(_pressed) + " at " + Point(_from)
					+ (_to != _from ? " to " + Point(_to) : ""));
			}

			void Finish()
			{
				if (_done)
					return;
				_done = true;
				UpdateManager.RemoveAction(_update);
			}
		}

		// What a tap or typing sets off usually goes through JavaScript and back before it shows,
		// and may animate, so the answer waits until the app settles (at least 0.1 s, at most
		// 3 s); a screenshot asked for next then shows the result.
		static void AnswerWhenSettled(int id, string text)
		{
			new AppScreen.Settle(new AppScreen.TextAnswer(id, text), 0.1, 3).Start();
		}

		// The first line of an argument, then name=value lines.
		sealed class Options
		{
			public readonly string Target;
			readonly Dictionary<string, string> _values = new Dictionary<string, string>();

			public Options(string argument)
			{
				var lines = argument.Split('\n');
				Target = lines[0].Trim();
				for (var i = 1; i < lines.Length; i++)
				{
					var equals = lines[i].IndexOf('=');
					if (equals > 0)
						_values[lines[i].Substring(0, equals).Trim()] = lines[i].Substring(equals + 1).Trim();
				}
			}

			public string Get(string name)
			{
				return _values.ContainsKey(name) ? _values[name] : null;
			}

			public float Number(string name, float otherwise)
			{
				var text = Get(name);
				if (text == null)
					return otherwise;
				// Uno does not follow 'out' through &&.
				float value;
				var isNumber = float.TryParse(text, out value);
				return isNumber ? value : otherwise;
			}
		}

		// The element under the point that takes touches, as Fuse routes a finger's.
		static Visual HitAt(Visual root, float2 point)
		{
			var hit = HitTestHelpers.HitTestNearest(root, point);
			var target = hit != null ? hit.HitObject : null;
			while (target != null && !target.IsContextEnabled)
				target = target.Parent;
			return target;
		}

		static PointerEventData NewData(float2 point)
		{
			return new PointerEventData()
			{
				PointIndex = TapPointIndex,
				WindowPoint = point,
				Timestamp = Time.FrameTime,
				PointerType = Uno.Platform.PointerType.Touch,
				IsPrimary = true,
			};
		}

		// "120,340", or the middle of an element, as AppQueries.Find names it.
		static bool TryGetPoint(string argument, out float2 point, out string error)
		{
			point = float2(0);
			error = null;
			var text = argument.Trim();
			var comma = text.IndexOf(',');
			if (comma > 0 && text.IndexOf('/') < 0 && text.IndexOf(':') < 0 && text[0] != '#' && text[0] != '"')
			{
				// Uno does not follow 'out' through ||, so each number is read on its own.
				float x;
				float y;
				var isX = float.TryParse(text.Substring(0, comma).Trim(), out x);
				var isY = float.TryParse(text.Substring(comma + 1).Trim(), out y);
				if (!isX || !isY)
				{
					error = "'" + text + "' is not a point; write it as x,y, e.g. 120,340.";
					return false;
				}
				point = float2(x, y);
				return true;
			}

			string path;
			var node = AppQueries.Find(text, out path, out error);
			if (node == null)
				return false;
			var element = node as Element;
			if (element == null)
			{
				error = AppQueries.Describe(node) + " is not an element on screen, so it cannot be touched.";
				return false;
			}
			if (!element.IsVisible || element.ActualSize.X <= 0 || element.ActualSize.Y <= 0)
			{
				error = AppQueries.Describe(element) + " is not on screen.";
				return false;
			}

			point = ToApp(element, element.ActualSize / 2);
			var hidden = WhyNotShown(element);
			if (hidden != null)
			{
				error = AppQueries.Describe(element) + " is " + hidden + "; scroll it into view first (scroll with no direction).";
				return false;
			}
			return true;
		}

		// Why a finger cannot reach the element's middle: off screen, or scrolled out of a
		// ScrollView it is in (which may still be on screen, under what is next to it). Null if
		// it can.
		internal static string WhyNotShown(Element element)
		{
			var point = ToApp(element, element.ActualSize / 2);
			var size = AppSize;
			if (point.X < 0 || point.Y < 0 || point.X > size.X || point.Y > size.Y)
				return "off screen, at " + Point(point);
			for (var v = element.Parent; v != null; v = v.Parent)
			{
				var scrollView = v as ScrollViewBase;
				if (scrollView == null)
					continue;
				var from = ToApp(scrollView, float2(0));
				var to = from + scrollView.ActualSize;
				if (point.X < from.X || point.Y < from.Y || point.X > to.X || point.Y > to.Y)
					return "scrolled out of view in " + AppQueries.Describe(scrollView);
			}
			return null;
		}

		// From an element's coordinates to the app's, through each parent.
		internal static float2 ToApp(Visual visual, float2 local)
		{
			var point = local;
			for (var v = visual; v.Parent != null; v = v.Parent)
				point = v.LocalToParent(point);
			return point;
		}

		internal static float2 AppSize
		{
			get { return Application.Instance.RootViewport.Size; }
		}

		// Argument: a TextInput (as AppQueries.Find takes it, or anything inside one), a newline,
		// then the text it gets as its value.
		public static void TypeText(int id, string argument)
		{
			var newline = argument.IndexOf('\n');
			var where = newline < 0 ? argument : argument.Substring(0, newline);
			var text = newline < 0 ? "" : argument.Substring(newline + 1);

			string path;
			string error;
			var node = AppQueries.Find(where.Trim(), out path, out error);
			if (node == null)
			{
				AppQueries.Send(id, false, error);
				return;
			}

			TextInputControl input = null;
			for (var n = node; n != null && input == null; n = n.Parent)
				input = n as TextInputControl;
			if (input == null)
			{
				AppQueries.Send(id, false, AppQueries.Describe(node) + " is not a TextInput.");
				return;
			}

			input.Value = text;
			AnswerWhenSettled(id, "Set " + AppQueries.Describe(input) + " to \"" + text + "\"");
		}

		internal static Visual RootVisual
		{
			get { return Application.Instance.RootViewport; }
		}

		static string Point(float2 point)
		{
			return AppQueries.Number(point.X) + "," + AppQueries.Number(point.Y);
		}

		// Once the app has settled (at most 1 s), so what has changed but not been drawn yet shows.
		public static void Screenshot(int id)
		{
			new AppScreen.Settle(new ScreenshotAnswer(id), 0.05, 1).Start();
		}

		static void TakeScreenshot(int id)
		{
			if defined(Android)
				ScreenshotAndroid(new ScreenshotAnswer(id).Done);
			else if defined(iOS)
				new ScreenshotAnswer(id).Done(ScreenshotIOS());
			else
				AppQueries.Send(id, false, "Screenshots are taken on Android and iOS only.");
		}

		sealed class ScreenshotAnswer : AppScreen.ISettled
		{
			readonly int _id;

			public ScreenshotAnswer(int id)
			{
				_id = id;
			}

			public void Settled(string note)
			{
				TakeScreenshot(_id);
			}

			// Any thread.
			public void Done(string png)
			{
				if (string.IsNullOrEmpty(png))
					AppQueries.Send(_id, false, "The app could not take a screenshot.");
				else
					AppQueries.Send(_id, true, png);
			}
		}

		// Fuse's root view, the one touches are measured in, one pixel a point.
		[Foreign(Language.ObjC)]
		static extern(iOS) string ScreenshotIOS()
		@{
			UIWindow* window = nil;
			for (UIScene* scene in [UIApplication sharedApplication].connectedScenes)
			{
				if (![scene isKindOfClass:[UIWindowScene class]])
					continue;
				for (UIWindow* w in ((UIWindowScene*)scene).windows)
					if (window == nil || w.isKeyWindow)
						window = w;
			}
			UIView* view = window.rootViewController.view ?: window;
			if (view == nil || view.bounds.size.width <= 0 || view.bounds.size.height <= 0)
				return nil;

			UIGraphicsImageRendererFormat* format = [UIGraphicsImageRendererFormat defaultFormat];
			format.scale = 1;
			// 8-bit sRGB: on wide-colour screens the default is 16 bits a channel, twice the size.
			format.preferredRange = UIGraphicsImageRendererFormatRangeStandard;
			UIGraphicsImageRenderer* renderer = [[UIGraphicsImageRenderer alloc] initWithBounds:view.bounds format:format];
			UIImage* image = [renderer imageWithActions:^(UIGraphicsImageRendererContext* context) {
				[view drawViewHierarchyInRect:view.bounds afterScreenUpdates:YES];
			}];
			return [UIImagePNGRepresentation(image) base64EncodedStringWithOptions:0];
		@}

		// Copies the window's pixels where Fuse's root view is (PixelCopy sees native and GL
		// views alike), then scales them to points. Before Android 8, draws the view instead.
		[Foreign(Language.Java)]
		static extern(Android) void ScreenshotAndroid(Action<string> done)
		@{
			final android.app.Activity activity = com.fuse.Activity.getRootActivity();
			android.view.ViewGroup content = (android.view.ViewGroup)activity.findViewById(android.R.id.content);
			final android.view.View view = content != null && content.getChildCount() > 0 ? content.getChildAt(0) : activity.getWindow().getDecorView();
			final int width = view.getWidth();
			final int height = view.getHeight();
			if (width <= 0 || height <= 0)
			{
				done.run(null);
				return;
			}

			final float density = activity.getResources().getDisplayMetrics().density;
			final android.graphics.Bitmap bitmap = android.graphics.Bitmap.createBitmap(width, height, android.graphics.Bitmap.Config.ARGB_8888);

			final java.util.function.Consumer<android.graphics.Bitmap> encode = new java.util.function.Consumer<android.graphics.Bitmap>() {
				public void accept(android.graphics.Bitmap pixels) {
					int w = Math.max(1, Math.round(width / density));
					int h = Math.max(1, Math.round(height / density));
					android.graphics.Bitmap scaled = android.graphics.Bitmap.createScaledBitmap(pixels, w, h, true);
					java.io.ByteArrayOutputStream png = new java.io.ByteArrayOutputStream();
					scaled.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, png);
					done.run(android.util.Base64.encodeToString(png.toByteArray(), android.util.Base64.NO_WRAP));
				}
			};

			if (android.os.Build.VERSION.SDK_INT < 26)
			{
				view.draw(new android.graphics.Canvas(bitmap));
				encode.accept(bitmap);
				return;
			}

			int[] at = new int[2];
			view.getLocationInWindow(at);
			android.graphics.Rect area = new android.graphics.Rect(at[0], at[1], at[0] + width, at[1] + height);
			android.view.PixelCopy.request(activity.getWindow(), area, bitmap, new android.view.PixelCopy.OnPixelCopyFinishedListener() {
				public void onPixelCopyFinished(int result) {
					if (result == android.view.PixelCopy.SUCCESS)
						encode.accept(bitmap);
					else
					{
						view.draw(new android.graphics.Canvas(bitmap));
						encode.accept(bitmap);
					}
				}
			}, new android.os.Handler(android.os.Looper.getMainLooper()));
		@}
	}
}
