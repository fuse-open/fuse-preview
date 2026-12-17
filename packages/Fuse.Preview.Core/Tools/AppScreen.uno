using Uno;
using Uno.Compiler.ExportTargetInterop;
using Uno.Text;
using Fuse;
using Fuse.Controls;
using Fuse.Elements;

namespace Outracks.Simulator.Client
{
	using Protocol;

	// What is on screen, as an agent needs it: the elements it can act on or read (AppQuery.Tree
	// "actionable"), waiting for the app to settle after an action or for an element to show
	// (AppQuery.Wait), and screenshots (AppQuery.Screenshot).
	static class AppScreen
	{
		const int MaxItems = 400;

		// {"w","h","items":[{"path","does","type","name","label","file","line","x","y","w","h"}...],"hidden":n}:
		// what can be tapped, typed into, scrolled, swiped, toggled or slid, and the texts, where a
		// finger can reach them; x, y, w and h are the part that shows. hidden counts the rest.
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
			var does = element != null && AppInput.HasArea(element) ? Does(element) : null;
			if (does != null)
			{
				if (AppInput.WhyNotShown(element) != null)
				{
					state.Hidden++;
					return;
				}

				// A list or pages hold items of their own; anything else is one item, named by the
				// text inside it.
				var holds = does == "scroll" || does == "swipe";
				var label = AppQueries.LabelOf(element) ?? (does == "text" || holds ? null : InnerLabel(element));
				if (does != "text" || !string.IsNullOrEmpty(label))
					Item(json, state, element, path, does, label);
				if (!holds)
					return;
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

		// The first text inside, for something to tap that has none of its own. An icon (a glyph
		// of an icon font) names it only when no words do, as menus often put one first.
		static string InnerLabel(Visual visual)
		{
			string icon = null;
			var label = InnerLabel(visual, ref icon);
			return label ?? icon;
		}

		static string InnerLabel(Visual visual, ref string icon)
		{
			for (var child = visual.FirstChild<Visual>(); child != null; child = child.NextSibling<Visual>())
			{
				if (!child.IsVisible)
					continue;
				var label = AppQueries.LabelOf(child);
				if (string.IsNullOrEmpty(label))
					label = InnerLabel(child, ref icon);
				else if (AppQueries.IsIcon(label))
				{
					if (icon == null)
						icon = label;
					label = null;
				}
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
				json.Append(",\"label\":" + AppQueries.Quote(AppQueries.Shorten(label)));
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
			var options = new AppInput.Options(argument);
			var seconds = Math.Max(0.1f, options.Number("seconds", 5));
			if (options.Target.Length == 0)
				new Settle(new TextAnswer(id, "Waited"), 0, seconds).Start();
			else
				new WaitFor(id, options.Target, options.Flag("gone"), seconds).Start();
		}

		// Until the element shows where a finger can reach it, or is gone, a frame at a time.
		sealed class WaitFor
		{
			readonly int _id;
			readonly string _target;
			readonly bool _gone;
			readonly double _seconds;
			readonly Action _update;
			double _start;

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
				var waited = Time.FrameTime - _start;
				Element shown;
				var done = AppQueries.Shows(_target, out shown) != _gone;
				if (!done && waited < _seconds)
					return;

				UpdateManager.RemoveAction(_update);
				var after = " after " + Seconds(waited) + ".";
				if (!done)
					AppQueries.Send(_id, false, (_gone ? _target + " still shows" : "Nothing shows " + _target) + after);
				else
					AppQueries.Send(_id, true, (_gone ? _target + " is gone" : AppQueries.Describe(shown) + " shows") + after);
			}
		}

		static string Seconds(double seconds)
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

		// Once the app has settled (at most 1 s), so what has changed but not been drawn yet shows.
		public static void Screenshot(int id)
		{
			new Settle(new ScreenshotAnswer(id), 0.05, 1).Start();
		}

		sealed class ScreenshotAnswer : ISettled
		{
			readonly int _id;

			public ScreenshotAnswer(int id)
			{
				_id = id;
			}

			public void Settled(string note)
			{
				if defined(Android)
					ScreenshotAndroid(Done);
				else if defined(iOS)
					Done(ScreenshotIOS());
				else if defined(DOTNET)
					ScreenshotDesktop(Done);
				else
					AppQueries.Send(_id, false, "Screenshots are taken on Android, iOS and desktop only.");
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

			final Runnable encode = new Runnable() {
				public void run() {
					int w = Math.max(1, Math.round(width / density));
					int h = Math.max(1, Math.round(height / density));
					android.graphics.Bitmap scaled = android.graphics.Bitmap.createScaledBitmap(bitmap, w, h, true);
					java.io.ByteArrayOutputStream png = new java.io.ByteArrayOutputStream();
					scaled.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, png);
					done.run(android.util.Base64.encodeToString(png.toByteArray(), android.util.Base64.NO_WRAP));
				}
			};

			if (android.os.Build.VERSION.SDK_INT < 26)
			{
				view.draw(new android.graphics.Canvas(bitmap));
				encode.run();
				return;
			}

			int[] at = new int[2];
			view.getLocationInWindow(at);
			android.graphics.Rect area = new android.graphics.Rect(at[0], at[1], at[0] + width, at[1] + height);
			android.view.PixelCopy.request(activity.getWindow(), area, bitmap, new android.view.PixelCopy.OnPixelCopyFinishedListener() {
				public void onPixelCopyFinished(int result) {
					if (result != android.view.PixelCopy.SUCCESS)
						view.draw(new android.graphics.Canvas(bitmap));
					encode.run();
				}
			}, new android.os.Handler(android.os.Looper.getMainLooper()));
		@}

		// Reads the rendered OpenGL backbuffer on desktop after the app has drawn its frame,
		// flips Y, and scales to logical points (1px = 1pt) to match mobile screenshots and AppInput.
		static extern(DOTNET) void ScreenshotDesktop(Action<string> done)
		{
			var root = Application.Instance != null ? Application.Instance.RootViewport : null;
			if (root == null)
			{
				done(null);
				return;
			}

			var visual = new DesktopCaptureVisual(root, done);
			root.Children.Add(visual);
			root.InvalidateVisual();
		}

		// Sits in Layer.Overlay with high ZOffset on RootViewport so DesktopRootViewport.Draw
		// draws the entire app (RootPanel, Layer.Layout) before calling our Draw(dc).
		extern(DOTNET) sealed class DesktopCaptureVisual : Visual
		{
			readonly RootViewport _root;
			readonly Action<string> _done;
			bool _captured;

			public DesktopCaptureVisual(RootViewport root, Action<string> done)
			{
				_root = root;
				_done = done;
				Layer = Layer.Overlay;
				ZOffset = 1000000f;
			}

			public override void Draw(DrawContext dc)
			{
				if (_captured)
					return;
				_captured = true;

				string base64 = null;
				try
				{
					var size = dc.GLViewportPixelSize;
					base64 = DesktopPng.Capture(size.X, size.Y, dc.Viewport.PixelsPerPoint);
				}
				catch (Exception)
				{
					base64 = null;
				}
				finally
				{
					UpdateManager.PostAction(Detach);
				}

				_done(base64);
			}

			void Detach()
			{
				if (_root.Children.Contains(this))
					_root.Children.Remove(this);
			}
		}

		// A number that changes when anything on screen moves, resizes, fades, scrolls, shows or
		// hides, or changes its text.
		static long Signature()
		{
			var root = AppInput.RootVisual;
			if (root == null)
				return 0;
			var count = 0;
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
