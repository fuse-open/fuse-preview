using Uno;
using Uno.Collections;
using Uno.Diagnostics;
using Fuse;
using Fuse.Controls;
using Fuse.Drawing;
using Fuse.Elements;

namespace Outracks.Simulator.Client
{
	using Protocol;

	// Where an element is on screen, for outlines drawn over the app.
	static class ScreenRect
	{
		// The axis-aligned box around the element's corners, in the overlay's coordinates
		// (x, y, width, height); false when it is not on screen.
		public static bool TryGet(Element element, Element overlay, out float4 rect)
		{
			rect = float4(0);
			var size = element.ActualSize;
			if (!element.IsVisible || size.X <= 0 || size.Y <= 0)
				return false;

			var toWorld = element.WorldTransform;
			var toOverlay = overlay.WorldTransformInverse;

			var a = ToOverlay(float2(0, 0), toWorld, toOverlay);
			var b = ToOverlay(float2(size.X, 0), toWorld, toOverlay);
			var c = ToOverlay(float2(0, size.Y), toWorld, toOverlay);
			var d = ToOverlay(size, toWorld, toOverlay);

			var min = Math.Min(Math.Min(a, b), Math.Min(c, d));
			var max = Math.Max(Math.Max(a, b), Math.Max(c, d));
			// A transform that flattens the element, e.g. scaled to 0 on one axis.
			if (!IsFinite(min) || !IsFinite(max))
				return false;

			// Off screen, e.g. Each items scrolled away; they must not use up a limit of outlines.
			var bounds = overlay.ActualSize;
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

	}

	// Outlines every element on screen ('fuse-preview bounds on'), in a color for its depth in
	// the tree, so sizes, gaps and overlaps show. Takes no touches; the app works as usual. The
	// outlines are found anew each frame and kept from frame to frame.
	sealed class BoundsOverlay : Panel
	{
		const int MaxOutlines = 400;

		static readonly float4[] Colors = new float4[]
		{
			float4(0.95f, 0.26f, 0.21f, 1), float4(0.13f, 0.59f, 0.95f, 1), float4(0.3f, 0.69f, 0.31f, 1),
			float4(1f, 0.6f, 0f, 1), float4(0.61f, 0.15f, 0.69f, 1), float4(0f, 0.74f, 0.83f, 1),
		};

		readonly List<Rectangle> _outlines = new List<Rectangle>();
		int _shown;

		public BoundsOverlay()
		{
			HitTestMode = HitTestMode.None;
		}

		protected override void OnRooted()
		{
			base.OnRooted();
			UpdateManager.AddAction(OnFrame);
		}

		protected override void OnUnrooted()
		{
			UpdateManager.RemoveAction(OnFrame);
			base.OnUnrooted();
		}

		void OnFrame()
		{
			_shown = 0;
			if (Context.App != null)
				Collect(Context.App, 0);
			for (var i = _shown; i < _outlines.Count; ++i)
				_outlines[i].Visibility = Visibility.Collapsed;
		}

		void Collect(Visual visual, int depth)
		{
			if (!visual.IsVisible || _shown >= MaxOutlines)
				return;

			var element = visual as Element;
			var rect = float4(0);
			if (element != null && ScreenRect.TryGet(element, this, out rect))
				Show(rect, Colors[depth % Colors.Length]);

			for (var child = visual.FirstChild<Visual>(); child != null; child = child.NextSibling<Visual>())
				Collect(child, depth + 1);
		}

		void Show(float4 rect, float4 color)
		{
			if (_shown == _outlines.Count)
			{
				var outline = new Rectangle();
				outline.Alignment = Alignment.TopLeft;
				outline.HitTestMode = HitTestMode.None;
				// iOS draws only centred strokes.
				var stroke = new Stroke(new SolidColor(color), 1);
				stroke.Alignment = StrokeAlignment.Center;
				outline.Stroke = stroke;
				_outlines.Add(outline);
				Children.Add(outline);
			}

			var shown = _outlines[_shown++];
			var margin = float4(rect.X, rect.Y, 0, 0);
			if (shown.Margin != margin)
				shown.Margin = margin;
			if (shown.Width.Value != rect.Z)
				shown.Width = rect.Z;
			if (shown.Height.Value != rect.W)
				shown.Height = rect.W;
			var shownStroke = shown.Stroke as Stroke;
			var brush = shownStroke != null ? shownStroke.Brush as SolidColor : null;
			if (brush != null && brush.Color != color)
				brush.Color = color;
			if (shown.Visibility != Visibility.Visible)
				shown.Visibility = Visibility.Visible;
		}
	}

	// Measures how often the app updates: the frames in the last half second, for the frame rate
	// counter, or over a longer time for 'fuse-preview stats'.
	class FrameMeter
	{
		readonly List<double> _intervals = new List<double>();
		double _last = -1;

		public void Start()
		{
			UpdateManager.AddAction(OnFrame);
		}

		public void Stop()
		{
			UpdateManager.RemoveAction(OnFrame);
		}

		void OnFrame()
		{
			var now = Clock.GetSeconds();
			if (_last >= 0)
				_intervals.Add(now - _last);
			_last = now;
			Frame();
		}

		protected virtual void Frame() {}

		protected void Reset()
		{
			_intervals.Clear();
		}

		public int Frames { get { return _intervals.Count; } }

		public double Seconds
		{
			get
			{
				var total = 0.0;
				foreach (var interval in _intervals)
					total += interval;
				return total;
			}
		}

		public double Longest
		{
			get
			{
				var longest = 0.0;
				foreach (var interval in _intervals)
					if (interval > longest)
						longest = interval;
				return longest;
			}
		}

		public int SlowerThan(double seconds)
		{
			var count = 0;
			foreach (var interval in _intervals)
				if (interval > seconds)
					count++;
			return count;
		}

		public void Clear()
		{
			_intervals.Clear();
		}
	}

	// A frame rate counter in a corner of the app ('fuse-preview perf on'): frames per second,
	// the average and the longest frame of the last half second. Takes no touches.
	// Kept inside the safe area, clear of the status bar, notch and Dynamic Island.
	sealed class PerformanceOverlay : SafeEdgePanel
	{
		readonly Text _text = new Text();
		readonly Meter _meter;

		public PerformanceOverlay()
		{
			HitTestMode = HitTestMode.None;
			PadEdges = SafeEdgePanelEdges.LeftTopRight;
			var box = new Panel();
			box.Alignment = Alignment.TopRight;
			box.Margin = float4(0, 4, 8, 0);
			box.Padding = float4(6, 3, 6, 3);
			box.Color = float4(0, 0, 0, 0.7f);
			box.HitTestMode = HitTestMode.None;
			_text.FontSize = 11;
			_text.Color = float4(1);
			_text.Value = "…";
			box.Children.Add(_text);
			Children.Add(box);
			_meter = new Meter(this);
		}

		protected override void OnRooted()
		{
			base.OnRooted();
			_meter.Start();
		}

		protected override void OnUnrooted()
		{
			_meter.Stop();
			base.OnUnrooted();
		}

		void Report()
		{
			var seconds = _meter.Seconds;
			if (seconds < 0.5)
				return;
			var fps = (int)Math.Floor(_meter.Frames / seconds + 0.5);
			var average = (int)Math.Floor(seconds / _meter.Frames * 1000 + 0.5);
			var longest = (int)Math.Floor(_meter.Longest * 1000 + 0.5);
			_text.Value = fps + " fps · " + average + " ms · max " + longest + " ms";
			_meter.Clear();
		}

		sealed class Meter : FrameMeter
		{
			readonly PerformanceOverlay _overlay;

			public Meter(PerformanceOverlay overlay)
			{
				_overlay = overlay;
			}

			protected override void Frame()
			{
				_overlay.Report();
			}
		}
	}

	// 'fuse-preview stats': measures for two seconds, then answers.
	sealed class StatsSampler : FrameMeter
	{
		const double Duration = 2;

		readonly int _id;
		double _started = -1;

		public StatsSampler(int id)
		{
			_id = id;
		}

		protected override void Frame()
		{
			var now = Clock.GetSeconds();
			if (_started < 0)
				_started = now;
			if (now - _started < Duration)
				return;
			Stop();

			var elements = 0;
			var visible = 0;
			if (Context.App != null)
				Count(Context.App, true, ref elements, ref visible);

			var seconds = Seconds;
			var memory = AppMemory.Megabytes;
			AppQueries.Send(_id, true, "{\"seconds\":" + Round(seconds)
				+ (memory >= 0 ? ",\"memory\":" + Round(memory) : "")
				+ ",\"frames\":" + Frames
				+ ",\"fps\":" + Round(seconds > 0 ? Frames / seconds : 0)
				+ ",\"average\":" + Round(Frames > 0 ? seconds / Frames * 1000 : 0)
				+ ",\"longest\":" + Round(Longest * 1000)
				+ ",\"slow\":" + SlowerThan(1.0 / 30)
				+ ",\"elements\":" + elements
				+ ",\"visible\":" + visible + "}");
		}

		internal static void Count(Visual visual, bool shown, ref int elements, ref int visible)
		{
			if (visual is Element)
			{
				elements++;
				if (shown && visual.IsVisible)
					visible++;
			}
			for (var child = visual.FirstChild<Visual>(); child != null; child = child.NextSibling<Visual>())
				Count(child, shown && visual.IsVisible, ref elements, ref visible);
		}

		static string Round(double value)
		{
			var tenths = (int)Math.Floor(value * 10 + 0.5);
			return (tenths / 10) + (tenths % 10 != 0 ? "." + (tenths % 10) : "");
		}
	}

	// While the dashboard is open (PreviewCommand.Metrics): how the last second went, sent to
	// the host as AppMetrics.
	sealed class MetricsSampler : FrameMeter
	{
		double _started = -1;

		protected override void Frame()
		{
			var now = Clock.GetSeconds();
			if (_started < 0)
				_started = now;
			if (now - _started < 1)
				return;

			var elements = 0;
			var visible = 0;
			if (Context.App != null)
				StatsSampler.Count(Context.App, true, ref elements, ref visible);
			var seconds = Seconds;
			Application.Instance.SendToHost(new AppMetrics(DeviceInfo.Name, AppMemory.Megabytes,
				seconds > 0 ? Frames / seconds : 0, Longest * 1000, SlowerThan(1.0 / 30), elements));

			Reset();
			_started = now;
		}
	}

	// Logs triggers turning on and off ('fuse-preview triggers on'), e.g. a WhileTrue or a
	// WhileActive, with where they are. Each frame it looks at every trigger's progress, so a
	// trigger that turns on and off again within one frame, such as a Clicked without
	// animations, is not seen.
	sealed class TriggerLog
	{
		Dictionary<Fuse.Triggers.Trigger, bool> _active = new Dictionary<Fuse.Triggers.Trigger, bool>();
		bool _first = true;

		public void Start()
		{
			UpdateManager.AddAction(OnFrame);
		}

		public void Stop()
		{
			UpdateManager.RemoveAction(OnFrame);
			_active.Clear();
		}

		void OnFrame()
		{
			var now = new Dictionary<Fuse.Triggers.Trigger, bool>();
			if (Context.App != null)
				Collect(Context.App, now);

			// Triggers that are on when the log starts are not news.
			if (!_first)
				foreach (var entry in now)
				{
					bool was;
					var known = _active.TryGetValue(entry.Key, out was);
					if (entry.Value != (known && was))
						Log(entry.Key, entry.Value);
				}
			_first = false;
			_active = now;
		}

		static void Collect(Node node, Dictionary<Fuse.Triggers.Trigger, bool> triggers)
		{
			var trigger = node as Fuse.Triggers.Trigger;
			if (trigger != null)
				triggers[trigger] = trigger.Progress > 0;
			var visual = node as Visual;
			if (visual == null)
				return;
			for (var child = visual.FirstChild<Node>(); child != null; child = child.NextSibling<Node>())
				Collect(child, triggers);
		}

		static void Log(Fuse.Triggers.Trigger trigger, bool on)
		{
			var text = "Trigger " + AppQueries.Describe(trigger);
			var parent = trigger.Parent;
			if (parent != null)
				text += " (in " + AppQueries.Describe(parent) + ")";
			Application.Instance.SendToHost(new DebugLog(DeviceInfo.GUID, DeviceInfo.Name, text + ": " + (on ? "on" : "off")));
		}
	}

	// Logs the app's network requests ('fuse-preview network on'): fetch and XMLHttpRequest, as
	// fetch is built on it. Each request is printed when it ends, with its status and time.
	// The app's network requests (XMLHttpRequest, and fetch, which uses it), logged ('fuse-preview
	// network on') and reported to the dashboard (AppNetwork) while it is open. XMLHttpRequest is
	// patched once; what it does after is up to the flags.
	static class NetworkLog
	{
		static bool _log;
		static bool _report;

		public static void Set(bool on)
		{
			_log = on;
			Install();
		}

		public static void Report(bool on)
		{
			_report = on;
			Install();
		}

		static void Install()
		{
			PreviewConsole.Run(Patch + "g.__fusePreviewNetwork = { log: " + (_log ? "true" : "false")
				+ ", report: " + (_report ? "true" : "false") + " };\n"
				+ "X || !(" + (_log ? "true" : "false") + ") ? undefined : console.log('Network: this app has no XMLHttpRequest to log');");
		}

		// Each request has an id unique across reloads; bodies are cut at 64 KB.
		const string Patch =
			"var g = (function() { return this; })();\n" +
			"var X = g.XMLHttpRequest;\n" +
			"if (X && !X.prototype.__fusePreviewSend) {\n" +
			"  var open = X.prototype.open, send = X.prototype.send, setHeader = X.prototype.setRequestHeader;\n" +
			"  var preview = require('FusePreview/Console'), next = 1, limit = 65536, run = Date.now().toString(36);\n" +
			"  var clip = function(s) { if (s == null) return null; s = String(s); return s.length > limit ? s.substring(0, limit) + '\\n... (' + s.length + ' characters in all)' : s; };\n" +
			"  var flags = function() { return g.__fusePreviewNetwork || {}; };\n" +
			// fetch reads every answer as an ArrayBuffer; text in one is decoded as UTF-8, without
			// TextDecoder, which the app's JavaScript may not have.
			"  var textual = /^\\s*(text\\/|application\\/(json|xml|javascript|x-www-form-urlencoded)|[^;]*\\+(json|xml))/i;\n" +
			"  var decode = function(buffer) {\n" +
			"    var bytes = new Uint8Array(buffer), n = Math.min(bytes.length, limit), s = '';\n" +
			"    for (var i = 0; i < n; i += 8192) s += String.fromCharCode.apply(null, bytes.subarray(i, Math.min(i + 8192, n)));\n" +
			"    try { s = decodeURIComponent(escape(s)); } catch (e) {}\n" +
			"    return bytes.length > limit ? s + '\\n... (' + bytes.length + ' bytes in all)' : s;\n" +
			"  };\n" +
			"  var typeOf = function(headers) { var m = /^content-type:\\s*(.*)$/im.exec(headers || ''); return m ? m[1] : ''; };\n" +
			"  X.prototype.__fusePreviewSend = send;\n" +
			"  X.prototype.open = function(method, url) {\n" +
			"    this.__fusePreview = { id: run + '-' + next++, method: String(method).toUpperCase(), url: String(url), headers: {} };\n" +
			"    return open.apply(this, arguments);\n" +
			"  };\n" +
			"  X.prototype.setRequestHeader = function(name, value) {\n" +
			"    if (this.__fusePreview) this.__fusePreview.headers[name] = String(value);\n" +
			"    return setHeader.apply(this, arguments);\n" +
			"  };\n" +
			"  X.prototype.send = function(body) {\n" +
			"    var xhr = this, r = xhr.__fusePreview, on = flags();\n" +
			"    if (r && (on.log || on.report)) {\n" +
			"      r.started = Date.now();\n" +
			"      if (on.report) preview.network(JSON.stringify({ id: r.id, method: r.method, url: r.url, started: r.started, requestHeaders: r.headers,\n" +
			"        requestBody: body == null ? null : typeof body === 'string' ? clip(body) : '(' + ((body.constructor && body.constructor.name) || typeof body) + ')' }));\n" +
			"      (function wait() {\n" +
			"        if (xhr.readyState !== 4) { setTimeout(wait, 50); return; }\n" +
			"        var ms = Date.now() - r.started, text = null, size = null, now = flags();\n" +
			// Reading a failed request can throw on Android; whatever it holds, its end is reported.
			"        var headers = '';\n" +
			"        try {\n" +
			"          headers = (xhr.getAllResponseHeaders && xhr.getAllResponseHeaders()) || '';\n" +
			"          if (!xhr.responseType || xhr.responseType === 'text') { text = clip(xhr.responseText); size = xhr.responseText == null ? 0 : xhr.responseText.length; }\n" +
			"          else if (xhr.responseType === 'json') { text = clip(JSON.stringify(xhr.response)); size = text ? text.length : 0; }\n" +
			"          else if (xhr.response && xhr.response.byteLength != null) {\n" +
			"            size = xhr.response.byteLength;\n" +
			"            text = textual.test(typeOf(headers)) ? decode(xhr.response) : '(binary, ' + size + ' bytes)';\n" +
			"          }\n" +
			"        } catch (e) {}\n" +
			"        if (now.log) console.log('Network: ' + r.method + ' ' + r.url + ' -> ' + (xhr.status || 'failed') + ' \\u00b7 ' + ms + ' ms');\n" +
			"        if (now.report) preview.network(JSON.stringify({ id: r.id, status: xhr.status || 0, statusText: xhr.statusText || '', duration: ms,\n" +
			"          responseHeaders: headers, responseBody: text, size: size, failed: !xhr.status }));\n" +
			"      })();\n" +
			"    }\n" +
			"    return send.apply(this, arguments);\n" +
			"  };\n" +
			"}\n";
	}
}
