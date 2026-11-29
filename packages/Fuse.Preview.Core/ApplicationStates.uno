using Uno;
using Uno.IO;
using Uno.Net;
using Uno.Net.Sockets;
using Uno.Collections;
using Uno.Compiler.ExportTargetInterop;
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


	// Uninitialized state

	sealed class Uninitialized : State
	{
		public override State OnUpdate()
		{
			if (Application.Instance.Reflection != null)
				return new ConnectingToProxy();

			return this;
		}

		public override State OnException(Exception e)
		{
			return new Faulted(e, new DialogButton("Try again", this));
		}
	}

	// Connecting states

	abstract class Connecting : State
	{
		public override State OnException(Exception e)
		{
			if (e is PreviewNotRunning)
				return new NoPreviewRunning();
			return new FailedToConnect(e);
		}
	}


	sealed class ConnectingToProxy : Connecting
	{
		readonly IPEndPoint[] _proxyEndpoints;
		Task<IPEndPoint[]> _connecting;

		public ConnectingToProxy(IPEndPoint[] proxyEndpoints)
		{
			_proxyEndpoints = proxyEndpoints;
		}

		public ConnectingToProxy()
		{
			_proxyEndpoints = RememberedComputer.With(Context.ProxyEndpoints);
		}

		public override State OnEnterState()
		{
			_connecting = ProxyClient.GetSimulatorEndpoint(_proxyEndpoints, Context.Project, Context.Defines);
			LoadingScreen.Show(Context.App, "Connecting", "Connecting to computer...");
			return this;
		}

		public override State OnUpdate()
		{
			if (_connecting.IsCompleted)
				return new ConnectingToHost(_connecting.Result);
			
			return this;
		}
	}

	sealed class ConnectingToHost : Connecting
	{
		readonly IPEndPoint[] _simulatorEndpoints;

		public ConnectingToHost(IEnumerable<IPEndPoint> simulatorEndpoints)
		{
			_simulatorEndpoints = simulatorEndpoints.ToArray();
		}

		Task<Socket> _connecting;

		public override State OnEnterState()
		{
			_connecting = ConnectToFirstRespondingEndpoint.Execute(_simulatorEndpoints);
			LoadingScreen.Show(Context.App, "Connecting", "Fetching project data from computer");

			return this;
		}

		public override State OnUpdate()
		{
			if (_connecting.IsCompleted)
			{
				var client = SimulatorClient.Open(_connecting.Result);
				// The host only answers apps that say hello first.
				client.Send(new Hello(Hello.CurrentProtocol, Context.Token, Hello.AppRole));
				return new Idle(client);
			}
			
			return this;
		}
	}

	// Connected states

	abstract class Connected : State
	{
		protected readonly SimulatorClient Client;

		protected Connected(
			SimulatorClient client)
		{
			Client = client;
		}

		public void Send(IBinaryMessage message)
		{
			Client.Send(message);
		}

		public override State OnEnterState()
		{
			if defined(PREVIEW)
				Log.SetHandler(SendDebugLog);
			else
				throw new InvalidOperationException("PREVIEW is not defined");

			Fuse.Diagnostics.DiagnosticReported += OnDiagnosticReported;
			Fuse.Diagnostics.DiagnosticDismissed += OnDiagnosticDismissed;
			return this;
		}

		public override void OnLeaveState()
		{
			Fuse.Diagnostics.DiagnosticReported -= OnDiagnosticReported;
			Fuse.Diagnostics.DiagnosticDismissed -= OnDiagnosticDismissed;
		}

		public override State OnException(Exception e)
		{
			var exceptions = Exceptions.Unpack(e);
			Exceptions.Send(Client, exceptions);
			var f = exceptions.Count == 1 ? exceptions[0] : e;
			return OnFaulted(f);
		}

		protected abstract State OnFaulted(Exception e);

		public override State OnUpdate()
		{
			IBinaryMessage message;
			while (Client.IncomingMessages.TryDequeue(out message))
			{
				var newState = NextState(message);
				if (newState != this) 
					return newState;
			}

			return this;
		}

		State NextState(IBinaryMessage message)
		{
			var bcg = message.TryParse(BytecodeGenerated.MessageType, (Func<System.IO.BinaryReader, BytecodeGenerated>)BytecodeGenerated.ReadDataFrom);

			if (bcg.HasValue)
			{
				Application.Instance.Errors.ClearUxErrors();
				return OnReify(bcg.Value);
			}

			var failed = message.TryParse(UxCompileFailed.MessageType, (Func<System.IO.BinaryReader, UxCompileFailed>)UxCompileFailed.ReadDataFrom);
			if (failed.HasValue)
			{
				Application.Instance.Errors.ShowUxErrors(failed.Value.Issues);
				return this;
			}

			var rebuild = message.TryParse(AppRebuild.MessageType, (Func<System.IO.BinaryReader, AppRebuild>)AppRebuild.ReadDataFrom);
			if (rebuild.HasValue)
			{
				Application.Instance.Errors.ShowRebuild(rebuild.Value.State, rebuild.Value.Lines);
				return this;
			}

			var bu = message.TryParse(BytecodeUpdated.MessageType, (Func<System.IO.BinaryReader, BytecodeUpdated>)BytecodeUpdated.ReadDataFrom);
			if (bu.HasValue)
				return OnExecute(bu.Value);

			var e = message.TryParse(Error.MessageType, (Func<System.IO.BinaryReader, Error>)Error.ReadDataFrom);
			if (e.HasValue)
				return OnConnectionError(e.Value);

			var command = message.TryParse(PreviewCommand.MessageType, (Func<System.IO.BinaryReader, PreviewCommand>)PreviewCommand.ReadDataFrom);
			if (command.HasValue)
				return OnCommand(command.Value);

			var query = message.TryParse(AppQuery.MessageType, (Func<System.IO.BinaryReader, AppQuery>)AppQuery.ReadDataFrom);
			if (query.HasValue)
			{
				AppQueries.Answer(query.Value);
				return this;
			}

			var highlight = message.TryParse(Highlight.MessageType, (Func<System.IO.BinaryReader, Highlight>)Highlight.ReadDataFrom);
			if (highlight.HasValue)
			{
				Application.Instance.SetHighlight(highlight.Value.IsClear ? null : highlight.Value.File, highlight.Value.Line,
					highlight.Value.Name, highlight.Value.ClassEndLine);
				return this;
			}

			return this;
		}

		// Commands typed in the fuse-preview terminal. Unknown ones are ignored, so a newer
		// fuse-preview can talk to an older app.

		State OnCommand(PreviewCommand command)
		{
			var app = Application.Instance;

			if (command.Name == PreviewCommand.OpenMenu)
				app.OpenDeveloperMenu();
			else if (command.Name == PreviewCommand.Restart)
			{
				app.RemoveDeveloperMenu();
				return Restart();
			}
			else if (command.Name == PreviewCommand.DesignOn)
				app.SetDesignMode(true);
			else if (command.Name == PreviewCommand.DesignOff)
				app.SetDesignMode(false);
			else if (command.Name.EndsWith(PreviewCommand.OnSuffix))
				app.SetTool(command.Name.Substring(0, command.Name.Length - PreviewCommand.OnSuffix.Length), true);
			else if (command.Name.EndsWith(PreviewCommand.OffSuffix))
				app.SetTool(command.Name.Substring(0, command.Name.Length - PreviewCommand.OffSuffix.Length), false);

			return this;
		}

		protected virtual State OnReify(BytecodeGenerated reify)
		{
			return new Reifying(Client, reify);
		}

		protected virtual State OnExecute(BytecodeUpdated args)
		{
			VirtualMachine.Execute(args.Function);
			return this;
		}

		protected virtual State OnConnectionError(Error error)
		{
			// Its write loop would otherwise run until a write fails.
			Client.Dispose();
			if (error.Exception.Type.FullName == Hello.RefusedType)
				return new PreviewRefused(error.Exception.Message);
			return new ConnectionLost(error.Exception);
		}

		static Dictionary<Fuse.Diagnostic, Protocol.Diagnostic> _activeDiagnostics = new Dictionary<Fuse.Diagnostic, Protocol.Diagnostic>();
		static object _mutex = new object();

		// Some diagnostics (JavaScript errors) are logged as well as reported; the host prints
		// the report, so the log line repeating it is not sent.
		static string _lastDiagnosticText;

		private void OnDiagnosticReported(Fuse.Diagnostic d)
		{
			lock(_mutex)
			{
				var text = d.ToString();
				_lastDiagnosticText = text;

				// Where in the UX it happened, if known; otherwise where in Fuse.
				var file = d.NearFileName != null ? d.NearFileName.ToString() : d.FilePath;
				var line = d.NearLineNumber != null ? (int)d.NearLineNumber : d.LineNumber;

				var diag = new Protocol.Diagnostic(DeviceInfo.GUID, DeviceInfo.Name, d.Message, text, file, line, 0);
				Client.Send(diag);
				if (!_activeDiagnostics.ContainsKey(d))
					_activeDiagnostics.Add(d, diag);
			}
			Application.Instance.PostDiagnostic(d, true);
		}

		private void OnDiagnosticDismissed(Fuse.Diagnostic d)
		{
			lock(_mutex)
			{
				Protocol.Diagnostic diag;
				if (_activeDiagnostics.TryGetValue(d, out diag))
				{
					Client.Send(new DismissDiagnostic(DeviceInfo.GUID, DeviceInfo.Name, diag.DiagnosticId));
					_activeDiagnostics.Remove(d);
				}
			}
			Application.Instance.PostDiagnostic(d, false);
		}

		public void DismissAllActiveDiagnostics()
		{
			lock (_mutex)
			{
				foreach (var k in _activeDiagnostics)
				{
					Client.Send(new DismissDiagnostic(DeviceInfo.GUID, DeviceInfo.Name, k.Value.DiagnosticId));
				}
				_activeDiagnostics.Clear();
			}
			Application.Instance.PostClearDiagnostics();
		}

		private void SendDebugLog(Uno.Diagnostics.LogLevel level, string text)
		{
			if (text == _lastDiagnosticText)
			{
				_lastDiagnosticText = null;
				return;
			}
			Client.Send(new DebugLog(DeviceInfo.GUID, DeviceInfo.Name, WithLevel(level, text)));
		}

		// DebugLog carries no level, so warnings and errors (console.warn, console.error) say
		// what they are in the text, as Fuse's own diagnostics already do; the host prints
		// "Error: " lines as errors.
		static string WithLevel(Uno.Diagnostics.LogLevel level, string text)
		{
			string label;
			if (level == Uno.Diagnostics.LogLevel.Warning)
				label = "Warning";
			else if (level == Uno.Diagnostics.LogLevel.Error || level == Uno.Diagnostics.LogLevel.Fatal)
				label = "Error";
			else
				return text;

			if (text == null || text.ToLower().StartsWith(label.ToLower()))
				return text;
			return label + ": " + text;
		}
	}

	sealed class Idle : Connected
	{
		public Idle(SimulatorClient client) 
			: base(client) 
		{ }

		public override State OnEnterState()
		{
			base.OnEnterState();
			LoadingScreen.Show(Context.App, "Loading", "Starting project...");
			return this;
		}

		protected override State OnFaulted(Exception e)
		{
			return new Crashed(Client, null, e);
		}

	}

	sealed class Reifying : Connected
	{
		readonly BytecodeGenerated _reify;
		readonly bool _fresh;

		// A fresh reify starts the app over; otherwise state such as the current page is kept.
		public Reifying(SimulatorClient client, BytecodeGenerated reify, bool fresh = false)
			: base(client)
		{
			_reify = reify;
			_fresh = fresh;
		}

		public override State OnEnterState()
		{
			base.OnEnterState();
			DismissAllActiveDiagnostics();

			if (_fresh)
				Application.Instance.ResetEverything();

			object previousState = null;
			if (!_fresh && Context.App.RootViewport != null)
				previousState = Context.App.RootViewport.SavePreviewState();

			UserAppState.Default.ApplyTo(Context.App);
			if (previousState != null && Context.App.RootViewport != null)
				Context.App.RootViewport.RestorePreviewState(previousState);

			VirtualMachine.Execute(_reify.Bytecode.Reify, Context.App);
			var userState = UserAppState.Save(Context.App);
			// The new UX may set the app's hit testing, which design mode turns off.
			Application.Instance.UpdateDesignMode();

			return new Running(Client, userState, _reify);
		}

		protected override State OnFaulted(Exception e)
		{
			return new Crashed(Client, _reify, e);
		}
	}

	// The bytecode calls SimulatedProperties by name (see UxProperties.cs), so the linker has
	// to be told to keep them.
	[Require("Entity", "Uno.UX.SimulatedProperties.Set(Uno.UX.PropertyObject,string,object,Uno.UX.IPropertyListener)")]
	[Require("Entity", "Uno.UX.SimulatedProperties.Get(Uno.UX.PropertyObject,string)")]
	public static class VirtualMachine
	{
		public static object Execute(Lambda lambda, params object[] arguments)
		{
			var scope = new Outracks.Simulator.Runtime.Environment(Optional.None<Outracks.Simulator.Runtime.Environment>());
			return new ScopeClosure(scope, Application.Instance.Reflection).Execute(lambda, arguments);
		}
	}

	sealed class Running : Connected
	{
		readonly BytecodeGenerated _runningReify;
		float _zoomWhenRooted;

		UserAppState _userApp;

		public Running(
			SimulatorClient client,
			UserAppState userApp,
			BytecodeGenerated runningReify)
			: base(client)
		{
			_userApp = userApp;
			_runningReify = runningReify;
		}

		public override State OnEnterState()
		{
			base.OnEnterState();
			_userApp.ApplyTo(Context.App);
			_zoomWhenRooted = QueryDensity();
			return this;
		}

		public override void OnLeaveState()
		{
			base.OnLeaveState();
			_userApp = UserAppState.Save(Context.App);
		}

		public override State OnUpdate()
		{
			var currentZoom = QueryDensity();
			if (currentZoom != _zoomWhenRooted)
			{
				debug_log "Density changed, reifying";
				return new Reifying(Client, _runningReify);
			}
				
			return base.OnUpdate();
		}

		protected override State OnFaulted(Exception e)
		{
			return new Crashed(Client, _runningReify, e);
		}

		public override State Restart()
		{
			return new Reifying(Client, _runningReify, true);
		}

		static float QueryDensity()
		{
			return Uno.Platform.Displays.MainDisplay.Density;
		}
	}

	// An exception stopped the app; the error overlay says which. Still connected, so saving
	// a file runs the new UX, and the overlay's Restart button runs the last one again.
	sealed class Crashed : Connected
	{
		readonly BytecodeGenerated _lastReify;
		readonly Exception _exception;

		public Crashed(SimulatorClient client, BytecodeGenerated lastReify, Exception exception)
			: base(client)
		{
			_lastReify = lastReify;
			_exception = exception;
		}

		public override State OnEnterState()
		{
			base.OnEnterState();
			Application.Instance.Errors.ShowCrash(_exception);
			return this;
		}

		public override void OnLeaveState()
		{
			base.OnLeaveState();
			Application.Instance.Errors.ClearCrash();
		}

		protected override State OnFaulted(Exception e)
		{
			return new Crashed(Client, _lastReify, e);
		}

		public override State Restart()
		{
			if (_lastReify == null)
				return this;
			return new Reifying(Client, _lastReify, true);
		}
	}

	internal static class Exceptions
	{
		public static void Send(SimulatorClient client, List<Exception> exceptions)
		{
			for (var i = 0; i < exceptions.Count; ++i)
			{
				var unpacked = exceptions[i];
				client.Send(new UnhandledException(DeviceInfo.GUID, DeviceInfo.Name, unpacked.Message, unpacked.StackTrace, unpacked.GetType().ToString()));
			}
		}

		public static List<Exception> Unpack(Exception e)
		{
			if (e is AggregateException)
			{
				var aggregate = (AggregateException)e;

				var exceptions = new List<Exception>();
				foreach (var inner in aggregate.InnerExceptions)
					exceptions.AddRange(Unpack(inner));
				return exceptions;
			}
			else if (e.InnerException != null)
			{
				return Unpack(e.InnerException);
			}
			else
			{
				return new List<Exception> { e };
			}
		}
	}

	// Error states

	static class WaysToConnect
	{
		// What the dialogs of an app that is not connected offer; retry names the last button.
		public static DialogButton[] Buttons(string retry)
		{
			return new DialogButton[]
			{
				new DialogButton("Scan QR code", new ScanningQrCode()),
				new DialogButton("Change IP", new ChangeIp()),
				new DialogButton(retry, new ConnectingToProxy()),
			};
		}
	}

	sealed class Faulted : ShowingModalDialog
	{
		// Before the app is connected, so the terminal knows nothing of it.
		public Faulted(Exception exception, params DialogButton[] buttons)
			: base(
				"The preview stopped with an exception",
				exception.GetType().ToString() + ": " + exception.Message,
				"",
				buttons)
		{ }
	}

	sealed class ConnectionLost : ShowingModalDialog 
	{
		public ConnectionLost(Exception exception)
			: this(ExceptionInfo.Capture(exception))
		{ }

		public ConnectionLost(ExceptionInfo exception)
			: base(
				"Connection lost",
				exception.Message,
				"",
				WaysToConnect.Buttons("Reconnect"))
		{ }
	}

	// fuse-preview would not talk to this app, e.g. because a different version built it.
	sealed class PreviewRefused : ShowingModalDialog
	{
		public PreviewRefused(string reason)
			: base(
				"fuse-preview refused this app",
				reason,
				"",
				new DialogButton("Try again", new ConnectingToProxy()))
		{ }
	}

	sealed class FailedToConnect : ShowingModalDialog
	{
		public FailedToConnect(Exception exception)
			: base(
				"Failed to connect",
				"Check that fuse-preview is running on your computer, and that this device is on the same network as it.",
				exception.Message,
				WaysToConnect.Buttons("Try again"))
		{ }
	}

	sealed class NoPreviewRunning : ShowingModalDialog
	{
		public NoPreviewRunning()
			: base(
				"fuse-preview is not running",
				"Start it on your computer from the project folder, e.g. 'fuse-preview android' or 'fuse-preview ios-sim', then try again.",
				"",
				WaysToConnect.Buttons("Try again"))
		{ }
	}

	// Scans the QR code 'fuse-preview --qr' shows, which says where the computer is, and
	// connects there. A code for another project is not used: its fuse-preview would refuse
	// this app.
	sealed class ScanningQrCode : State
	{
		readonly object _lock = new object();
		bool _ended;
		string _code;
		string _failure;

		public override State OnEnterState()
		{
			LoadingScreen.Show(Context.App, "Scan QR code", "Scan the QR code that 'fuse-preview --qr' shows on your computer.");
			QrScanner.Scan(OnCode, OnFailed);
			return this;
		}

		public override State OnException(Exception e)
		{
			return new NotConnected("Could not scan: " + e.Message);
		}

		void OnCode(string code)
		{
			lock (_lock)
			{
				_code = code;
				_ended = true;
			}
		}

		void OnFailed(string failure)
		{
			lock (_lock)
			{
				_failure = failure;
				_ended = true;
			}
		}

		public override State OnUpdate()
		{
			string code = null;
			string failure = null;
			lock (_lock)
			{
				if (!_ended)
					return this;
				code = _code;
				failure = _failure;
			}

			if (code == null)
				return new NotConnected(failure ?? "");

			var link = PreviewLink.Parse(code);
			if (link == null)
				return new NotConnected("That is not a QR code from fuse-preview. Run 'fuse-preview <target> --qr' on your computer and scan the code it shows.");

			var project = PreviewLink.ProjectName(Context.Project);
			if (link.Project != project)
				return new NotConnected("That QR code is for the project " + link.Project + ", and this app previews " + project
					+ ". Scan the code fuse-preview shows for " + project + ", or install the app for " + link.Project + ".");

			var endpoints = new List<IPEndPoint>();
			foreach (var host in link.Hosts)
			{
				try
				{
					endpoints.Add(new IPEndPoint(IPAddress.Parse(host), link.Port));
				}
				catch (Exception)
				{
					// Not an address this device understands, e.g. IPv6 where it has none.
				}
			}
			if (endpoints.Count == 0)
				return new NotConnected("The QR code has no address this device can use.");

			var found = endpoints.ToArray();
			RememberedComputer.Remember(found);
			return new ConnectingToProxy(found);
		}
	}

	// After scanning ended without connecting, e.g. cancelled or a code for another project.
	sealed class NotConnected : ShowingModalDialog
	{
		public NotConnected(string reason)
			: base(
				"Not connected",
				reason.Length > 0 ? reason : "Scan the QR code 'fuse-preview --qr' shows, type the computer's IP, or try again.",
				"",
				WaysToConnect.Buttons("Try again"))
		{ }
	}

	sealed class ChangeIp : ShowingPrompt
	{
		public ChangeIp(string body = "")
			: base("Connect to IP", body + "\nE.g. '192.168.1.1'")
		{
		}

		protected override State OnOk(string input)
		{
			var endpoints = new[]
			{
				new IPEndPoint(IPAddress.Parse(input), Context.ProxyEndpoints[0].Port)
			};
			RememberedComputer.Remember(endpoints);
			return new ConnectingToProxy(endpoints);
		}

		protected override State OnCancel()
		{
			return new ConnectingToProxy();
		}

		public override State OnException(Exception e)
		{
			return new ChangeIp(e.Message);
		}
	}
}
