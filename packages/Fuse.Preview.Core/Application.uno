using System;
using Uno;
using Uno.IO;
using Uno.UX;
using Uno.Net;
using Uno.Collections;
using Fuse;
using Uno.Diagnostics;
using Fuse.Controls;
using Fuse.Elements;
using Fuse.Input;

namespace Outracks.Simulator.Client
{
	using Bytecode;
	using Protocol;
	using Runtime;

	public class Application : Fuse.App, IPointerEventResponder
	{
		State _state = new Uninitialized();
		IPointerEventResponder _defaultPointerEventResponder;
		readonly ConcurrentQueue<Action> _dispatcher = new ConcurrentQueue<Action>();

		public IReflection Reflection { get; set; }

		public static Application Instance
		{
			get { return (Application)Uno.Application.Current; }
		}

		// fuse-preview generates a subclass that passes where to find it, and the token it
		// accepts from this app.
		public Application(IPEndPoint[] proxyEndpoints, string project, string[] defines, string token)
		{
			Context.SetGlobals(proxyEndpoints, project, defines, token);

			_defaultPointerEventResponder = Pointer.EventResponder;
			Pointer.EventResponder = this;
			UnhandledException += OnUnhandledException;

			var fakeApp = new FakeApp(this);
			UserAppState.Default = UserAppState.Save(fakeApp);

			if defined(CPLUSPLUS || DOTNET)
			{
				// The overlay sits in front of the app. On iOS and Android it becomes a native view,
				// which would take every touch meant for the app (scrolling, buttons) unless it
				// is excluded from hit testing.
				var overlay = new Panel();
				overlay.HitTestMode = Fuse.Elements.HitTestMode.None;
				ResetEverything(overlay);
			}

			_developerMenu = new Outracks.Simulator.DeveloperMenu();
			ListenForMenuGestures();
			_errorOverlay = new Outracks.Simulator.ErrorOverlay();
			_designOverlay = new Outracks.Simulator.DesignOverlay();
			_designOverlay.Selected = OnElementSelected;
		}

		public void ResetEverything(object overlay = null)
		{
			// The menu is one of the children cleared below, and must not be taken for the overlay.
			if (_developerMenu != null && Children.Contains(_developerMenu))
				Children.Remove(_developerMenu);
			// So is the error overlay, which outlives the reset (it may be showing why the app was reset).
			if (_errorOverlay != null && Children.Contains(_errorOverlay))
				Children.Remove(_errorOverlay);
			if (_designOverlay != null && Children.Contains(_designOverlay))
				Children.Remove(_designOverlay);

			var fakeApp = new FakeApp(this);

			Context.SetApp(fakeApp);

			try
			{
				foreach (var panel in Children)
					((Panel)panel).Children.Clear();

				Children.Clear();
			} 
			catch( Exception e ) 
			{
				Fuse.Diagnostics.UnknownException("Failed to properly reset. Try exiting Fuse and restarting.",
					e, this );
			}
			
			var p = new Panel();

			if (overlay != null)
				p.Children.Add((Node)overlay);
			else if (Children.Count > 0 && ((Panel)Children[0]).Children.Count > 0)
				p.Children.Add((Node)((Panel)Children[0]).Children[0]);

			p.Children.Add(fakeApp);
			Children.Add(p);

			if (_errorOverlay != null)
				UpdateErrorOverlay();
			if (_designOverlay != null)
				UpdateDesignMode();
		}

		Outracks.Simulator.ErrorOverlay _errorOverlay;

		// What went wrong: UX that does not compile, an exception, errors the app reports.
		public Outracks.Simulator.ErrorOverlay Errors
		{
			get { return _errorOverlay; }
		}

		// Shows the error overlay in front of the app, but behind the developer menu.
		public void UpdateErrorOverlay()
		{
			var shown = Children.Contains(_errorOverlay);
			if (_errorOverlay.HasSomethingToShow && !shown)
				Children.Insert(BehindMenu(), _errorOverlay);
			else if (!_errorOverlay.HasSomethingToShow && shown)
				Children.Remove(_errorOverlay);
		}

		// Design mode freezes the app as it is, so an editor can point at its elements: the app
		// takes no touches (animations and JavaScript keep running), and the design overlay
		// outlines what the last Highlight points at. The overlay and menu in front still work.
		bool _designMode;
		Outracks.Simulator.DesignOverlay _designOverlay;

		// In design mode, selects the element at a point as a tap does; null if none is there.
		public Element SelectInDesignMode(float2 windowPoint)
		{
			return _designOverlay != null ? _designOverlay.SelectAt(windowPoint) : null;
		}

		// The app whose hit testing design mode turned off, and what to set it back to.
		FakeApp _frozenApp;
		Fuse.Elements.HitTestMode _frozenAppHitTestMode;

		public void SetDesignMode(bool on)
		{
			if (on == _designMode)
				return;
			_designMode = on;
			UpdateDesignMode();
			_developerMenu.Refresh();
		}

		public bool DesignMode
		{
			get { return _designMode; }
		}

		// Whether the app is connected to fuse-preview, which design mode needs.
		public bool IsConnected
		{
			get { return _state is Connected; }
		}

		// A switch in the developer menu: the host turns it on or off for every app, as the
		// terminal does, and tells this one too; it is set here at once as well, so the menu
		// does not wait for the answer.
		public void SwitchFromMenu(string name, bool on)
		{
			if (name == Protocol.PreviewCommand.Design)
			{
				SendToHost(new Protocol.PreviewCommand(on ? Protocol.PreviewCommand.DesignOn : Protocol.PreviewCommand.DesignOff));
				SetDesignMode(on && IsConnected);
				return;
			}
			SendToHost(new Protocol.PreviewCommand(name + (on ? Protocol.PreviewCommand.OnSuffix : Protocol.PreviewCommand.OffSuffix)));
			SetTool(name, on);
		}

		// Debugging aids, each on or off (PreviewCommand.Bounds...). The overlays sit in front of
		// the app and take no touches.
		BoundsOverlay _boundsOverlay;
		PerformanceOverlay _performanceOverlay;
		TriggerLog _triggerLog;
		bool _networkLog;
		MetricsSampler _metrics;

		public bool IsToolOn(string tool)
		{
			if (tool == Protocol.PreviewCommand.Bounds)
				return _boundsOverlay != null;
			if (tool == Protocol.PreviewCommand.Performance)
				return _performanceOverlay != null;
			if (tool == Protocol.PreviewCommand.Triggers)
				return _triggerLog != null;
			if (tool == Protocol.PreviewCommand.Network)
				return _networkLog;
			if (tool == Protocol.PreviewCommand.Metrics)
				return _metrics != null;
			return false;
		}

		public void SetTool(string tool, bool on)
		{
			if (tool == Protocol.PreviewCommand.Bounds)
				_boundsOverlay = SetOverlay(_boundsOverlay, on ? new BoundsOverlay() : null);
			else if (tool == Protocol.PreviewCommand.Performance)
				_performanceOverlay = SetOverlay(_performanceOverlay, on ? new PerformanceOverlay() : null);
			else if (tool == Protocol.PreviewCommand.Triggers)
			{
				if (_triggerLog != null)
					_triggerLog.Stop();
				_triggerLog = on ? new TriggerLog() : null;
				if (_triggerLog != null)
					_triggerLog.Start();
			}
			else if (tool == Protocol.PreviewCommand.Network)
			{
				_networkLog = on;
				NetworkLog.Set(on);
			}
			else if (tool == Protocol.PreviewCommand.Metrics && on != (_metrics != null))
			{
				if (_metrics != null)
					_metrics.Stop();
				_metrics = on ? new MetricsSampler() : null;
				if (_metrics != null)
					_metrics.Start();
				NetworkLog.Report(on);
			}
			_developerMenu.Refresh();
		}

		// Keeps an overlay that is on, as the command may come again, e.g. when reconnecting.
		T SetOverlay<T>(T current, T wanted) where T : Visual
		{
			if (wanted != null && current != null)
				return current;
			if (current != null)
				Children.Remove(current);
			// Behind the developer menu, which may be the one turning it on.
			if (wanted != null)
				Children.Insert(BehindMenu(), wanted);
			return wanted;
		}

		// Where an overlay goes to be in front of the app: behind the developer menu, which is the
		// first child while it is open.
		int BehindMenu()
		{
			return Children.Contains(_developerMenu) ? 1 : 0;
		}

		// A tap in design mode, outlined here already: the host outlines its line in the other
		// apps, has the editors show the line and the dashboard select the element.
		void OnElementSelected(Fuse.Elements.Element element)
		{
			SendToHost(new Protocol.ElementSelected(element.SourceFileName, element.SourceLineNumber,
				Outracks.Simulator.Client.AppQueries.PathOf(element) ?? ""));
		}

		// Dropped when the app is not connected. Any thread: sending only queues the message.
		public void SendToHost(IBinaryMessage message)
		{
			var connected = _state as Connected;
			if (connected != null)
				connected.Send(message);
		}

		// Kept while design mode is off, and across reloads: the overlay finds the elements anew
		// every frame.
		public void SetHighlight(string file, int line, string name, int classEndLine)
		{
			_designOverlay.SetHighlight(file, line, name, classEndLine);
		}

		public void SetHighlightPath(string path, string file, int line)
		{
			_designOverlay.SetHighlightPath(path, file, line);
		}

		// Called again whenever the app is replaced or reloaded. Turning hit testing off on the
		// app's root also stops the native views under it from taking touches: on iOS the root
		// view stops interacting, on Android it intercepts its children's touches, and Fuse skips
		// the subtree. Touches then reach the application, so the three-finger hold still works.
		public void UpdateDesignMode()
		{
			var app = _designMode ? Context.App : null;

			if (_frozenApp != null && _frozenApp != app)
			{
				_frozenApp.HitTestMode = _frozenAppHitTestMode;
				_frozenApp = null;
			}

			if (app != null)
			{
				if (_frozenApp != app)
				{
					_frozenApp = app;
					_frozenAppHitTestMode = app.HitTestMode;
				}
				if (app.HitTestMode != Fuse.Elements.HitTestMode.None)
					app.HitTestMode = Fuse.Elements.HitTestMode.None;
			}

			// In front of the app, behind the error overlay and the developer menu.
			var shown = Children.Contains(_designOverlay);
			if (_designMode && !shown)
			{
				var index = BehindMenu();
				if (Children.Contains(_errorOverlay))
					index++;
				Children.Insert(index, _designOverlay);
			}
			else if (!_designMode && shown)
				Children.Remove(_designOverlay);
		}

		// Diagnostics are reported from any thread; they reach the overlay in OnUpdate.
		// A change without a diagnostic clears them all.
		sealed class DiagnosticChange
		{
			public Fuse.Diagnostic Diagnostic;
			public bool Reported;
		}

		readonly ConcurrentQueue<DiagnosticChange> _diagnosticChanges = new ConcurrentQueue<DiagnosticChange>();

		public void PostDiagnostic(Fuse.Diagnostic diagnostic, bool reported)
		{
			_diagnosticChanges.Enqueue(new DiagnosticChange { Diagnostic = diagnostic, Reported = reported });
		}

		public void PostClearDiagnostics()
		{
			_diagnosticChanges.Enqueue(new DiagnosticChange());
		}

		void ApplyDiagnosticChanges()
		{
			DiagnosticChange change;
			while (_diagnosticChanges.TryDequeue(out change))
			{
				if (change.Diagnostic == null)
					_errorOverlay.ClearDiagnostics();
				else if (change.Reported)
					_errorOverlay.AddDiagnostic(change.Diagnostic);
				else
					_errorOverlay.RemoveDiagnostic(change.Diagnostic);
			}
		}


		// Holding three fingers on the screen for a second opens the developer menu.
		List<PointerPressedArgs> pointers = new List<PointerPressedArgs>();
		
		public void OnPointerPressed(PointerPressedArgs args)
		{
			pointers.Add(args);
			if (pointers.Count == 3)
				Fuse.Timer.Wait(1, OnThreeFingerHold);

			_defaultPointerEventResponder.OnPointerPressed(args);
		}

		Outracks.Simulator.DeveloperMenu _developerMenu;

		void OnThreeFingerHold()
		{
			if (pointers.Count != 3) return;

			// Cancel other gestures
			for (int i = 0; i < pointers.Count; i++)
			{
				if (pointers[i].TryHardCapture(this, DoNothing))
					pointers[i].ReleaseCapture(this);
			}

			OpenDeveloperMenu();
		}

		// The first child is drawn in front, so the menu covers the app.
		public void OpenDeveloperMenu()
		{
			if (!Children.Contains(_developerMenu))
				Children.Insert(0, _developerMenu);
		}

		void ToggleDeveloperMenu()
		{
			if (Children.Contains(_developerMenu) && _developerMenu.Parent != null)
				CloseDeveloperMenu();
			else
				OpenDeveloperMenu();
		}

		// Besides the three-finger hold, which simulators make hard: shaking the device (Device >
		// Shake, Ctrl+Cmd+Z, in the iOS simulator) and the menu key (Cmd+M in the Android emulator,
		// or 'adb shell input keyevent 82').
		void ListenForMenuGestures()
		{
			Keyboard.KeyPressed.AddGlobalHandler(OnKeyPressed);
			if defined(iOS)
				ShakeListener.Listen(OnShake);
		}

		void OnKeyPressed(object sender, KeyPressedArgs args)
		{
			if (args.Key == Uno.Platform.Key.MenuButton)
				ToggleDeveloperMenu();
		}

		// On iOS's main thread.
		void OnShake()
		{
			UpdateManager.PostAction(ToggleDeveloperMenu);
		}

		public void CloseDeveloperMenu()
		{
			// The app is not a visual; the menu's parent removes it, with its animation.
			if (Children.Contains(_developerMenu) && _developerMenu.Parent != null)
				_developerMenu.Parent.BeginRemoveVisual(_developerMenu);
		}

		// Runs the current UX again from a clean state, without asking the host for anything.
		public void RestartApp()
		{
			_dispatcher.Enqueue(RestartNow);
		}

		void RestartNow()
		{
			RemoveDeveloperMenu();
			SetState(_state.Restart());
		}

		// Without the closing animation: the app is reset right after, and a native view
		// removed while it animates out could stay on top of the app and take its touches.
		public void RemoveDeveloperMenu()
		{
			if (Children.Contains(_developerMenu))
				Children.Remove(_developerMenu);
		}

		void DoNothing() { }

		public void OnPointerMoved(PointerMovedArgs args)
		{
			_defaultPointerEventResponder.OnPointerMoved(args);
		}

		public void OnPointerReleased(PointerReleasedArgs args)
		{
			for (int i = 0; i < pointers.Count; i++)
				if (pointers[i].PointIndex == args.PointIndex)
				{
					pointers.RemoveAt(i);
					break;
				}

			_defaultPointerEventResponder.OnPointerReleased(args);
		}

		public void OnPointerWheelMoved(PointerWheelMovedArgs args)
		{
			_defaultPointerEventResponder.OnPointerWheelMoved(args);
		}


		ConcurrentQueue<Exception> _exception = new ConcurrentQueue<Exception>();
 
		void OnUnhandledException(object sender, UnhandledExceptionArgs args)
		{
			args.IsHandled = true;
			_exception.Enqueue(args.Exception);
		}

		protected override void OnUpdate()
		{
			// Only the last exception counts; one thrown while already showing a failure is
			// not shown over it.
			Exception exception = null, t;
			while (_exception.TryDequeue(out t))
				exception = t;
			if (exception != null && !(_state is Faulted || _state is Crashed))
			{
				ResetEverything();
				SetState(_state.OnException(exception));
			}
			
			Action action;
			while (_dispatcher.TryDequeue(out action))
				action();

			ApplyDiagnosticChanges();

			SetState(_state.OnUpdate());
			base.OnUpdate();
		}

		void SetState(State nextState)
		{
			while (nextState != _state)
			{
				_state.OnLeaveState();
				_state = nextState;
				nextState = _state.OnEnterState();
			}

			// Without the host nothing could turn design mode off, and the dialogs shown
			// meanwhile are part of the frozen app.
			if (_designMode && !(_state is Connected))
				SetDesignMode(false);
		}
	}

	abstract class State
	{
		public virtual State OnEnterState()
		{
			return this;
		}

		public virtual void OnLeaveState()
		{
		}

		public virtual State OnUpdate()
		{
			return this;
		}

		// Only a running app can restart.
		public virtual State Restart()
		{
			return this;
		}

		public abstract State OnException(Exception e);
	}

}
