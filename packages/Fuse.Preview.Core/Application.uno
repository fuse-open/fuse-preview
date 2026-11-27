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
	using Runtime;
	using Bytecode;
	using Protocol;
	using Runtime;
	using Fuse;
	using Fuse.Input;
	
	
	public class Application : Fuse.App, IPointerEventResponder
	{
		State _state = new Uninitialized();
		IPointerEventResponder _defaultPointerEventResponder;
		readonly ConcurrentQueue<Action> _dispatcher = new ConcurrentQueue<Action>();

		public IReflection Reflection { get; set; }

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

			if defined(CPLUSPLUS)
			{
				// The overlay sits in front of the app. On iOS and Android it becomes a native view,
				// which would take every touch meant for the app (scrolling, buttons) unless it
				// is excluded from hit testing.
				var overlay = new Panel();
				overlay.HitTestMode = Fuse.Elements.HitTestMode.None;
				ResetEverything(true, overlay);
			}

			_developerMenu = new Outracks.Simulator.DeveloperMenu();
			_errorOverlay = new Outracks.Simulator.ErrorOverlay();
		}

		public void ResetEverything(bool initial, object overlay = null)
		{
			// The menu is one of the children cleared below, and must not be taken for the overlay.
			if (_developerMenu != null && Children.Contains(_developerMenu))
				Children.Remove(_developerMenu);
			// So is the error overlay, which outlives the reset (it may be showing why the app was reset).
			if (_errorOverlay != null && Children.Contains(_errorOverlay))
				Children.Remove(_errorOverlay);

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
				Children.Insert(Children.Contains(_developerMenu) ? 1 : 0, _errorOverlay);
			else if (!_errorOverlay.HasSomethingToShow && shown)
				Children.Remove(_errorOverlay);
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
			if defined(!DOTNET)
			{
				pointers.Add(args);
				if (pointers.Count == 3)
					Fuse.Timer.Wait(1, OnThreeFingerHold);
			}
			
			//SetState(_state.OnPointerPressed(args));
			//if (!args.IsHandled)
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
			//SetState(_state.OnPointerPressed(args));
			//if (!args.Handled)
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

			//SetState(_state.OnPointerPressed(args));
			//if (!args.Handled)
				_defaultPointerEventResponder.OnPointerReleased(args);
		}

		public void OnPointerWheelMoved(PointerWheelMovedArgs args)
		{
			//SetState(_state.OnPointerPressed(args));
			//if (!args.Handled)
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
			Exception exception = null, t;
			//drop all but last one
			while (_exception.TryDequeue(out t))
				exception = t;
			if (exception != null)
			{
				//A quick fix, a more proper fix would be https://github.com/fusetools/Fuse/issues/2174
				if (_state is Faulted || _state is Crashed)
				{
					//debug_log exception.Message;
					//debug_log "Failure state within a failed state. Simply ignoring that.";
				}
				else
				{
					ResetEverything(false);
					SetState(_state.OnException(exception));
				}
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
