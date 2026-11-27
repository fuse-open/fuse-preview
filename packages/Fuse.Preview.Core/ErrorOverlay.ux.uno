using Uno;
using Uno.Collections;
using Outracks.Simulator.Client;
using Outracks.Simulator.Protocol;

namespace Outracks.Simulator
{
	// What the error overlay shows, most important first: a rebuild of the app, which replaces
	// whatever is wrong with the running one, then an exception that stopped the app, then UX
	// that does not compile, then errors the running app reported. The application
	// adds the overlay while there is something to show and the user has not dismissed it.
	// Text is kept short so the card fits on a phone; the terminal has everything.
	public partial class ErrorOverlay
	{
		const int MaxLines = 8;
		const int MaxLineLength = 300;
		const int MaxDiagnosticsShown = 3;

		string _crashTitle;
		string _crashMessage;
		string _crashDetails;
		string[] _uxErrors;
		string _rebuildState;
		string[] _rebuildLines;
		readonly List<Fuse.Diagnostic> _diagnostics = new List<Fuse.Diagnostic>();
		bool _dismissed;

		public bool HasSomethingToShow
		{
			get { return !_dismissed && (_rebuildState != null || _crashMessage != null || _uxErrors != null || _diagnostics.Count > 0); }
		}

		// AppRebuild: Building with the files that changed, Failed with the build errors, or Done.
		public void ShowRebuild(string state, string[] lines)
		{
			if (state == AppRebuild.Building || state == AppRebuild.Failed)
			{
				_rebuildState = state;
				_rebuildLines = lines;
				Changed(true);
			}
			else
			{
				_rebuildState = null;
				Changed(false);
			}
		}

		public void ShowCrash(Exception e)
		{
			// A JavaScript error says where in the script it happened; the Uno stack trace
			// would only show the JavaScript engine.
			var script = e as Fuse.Scripting.ScriptException;
			if (script != null)
			{
				_crashTitle = "JavaScript error";
				_crashMessage = (string.IsNullOrEmpty(script.Name) ? "" : script.Name + ": ") + script.Message;
				_crashDetails = ScriptLocation(script);
			}
			else
			{
				_crashTitle = "The app stopped with an exception";
				_crashMessage = e.GetType().ToString() + ": " + e.Message;
				_crashDetails = StackFrames(e.StackTrace);
			}
			Changed(true);
		}

		public void ClearCrash()
		{
			_crashMessage = null;
			Changed(false);
		}

		public void ShowUxErrors(string[] issues)
		{
			_uxErrors = issues;
			Changed(true);
		}

		public void ClearUxErrors()
		{
			_uxErrors = null;
			Changed(false);
		}

		// Warnings are left to the terminal; only errors are worth covering the app for.
		public void AddDiagnostic(Fuse.Diagnostic d)
		{
			if (d.Type != Fuse.DiagnosticType.UserError && d.Type != Fuse.DiagnosticType.InternalError)
				return;
			_diagnostics.Add(d);
			Changed(true);
		}

		public void RemoveDiagnostic(Fuse.Diagnostic d)
		{
			if (_diagnostics.Remove(d))
				Changed(false);
		}

		public void ClearDiagnostics()
		{
			if (_diagnostics.Count == 0)
				return;
			_diagnostics.Clear();
			Changed(false);
		}

		// Something new is shown even if the user dismissed what was there before.
		void Changed(bool somethingNew)
		{
			if (somethingNew)
				_dismissed = false;

			var info = false;
			if (_rebuildState == AppRebuild.Building)
			{
				info = true;
				Show("Rebuilding the app",
					_rebuildLines.Length == 0 ? "" : Join(_rebuildLines, 3) + " changed.",
					"",
					"It restarts with the new code once it is built. UX saved meanwhile is loaded then. The fuse-preview terminal shows the build.");
			}
			else if (_rebuildState == AppRebuild.Failed)
			{
				Show(_rebuildLines.Length == 1 ? "The app does not build" : "The app does not build (" + _rebuildLines.Length + " errors)",
					Join(_rebuildLines, MaxLines), "",
					"The app keeps running the previous build. Fix the code and save to build it again.");
			}
			else if (_crashMessage != null)
			{
				Show(_crashTitle, _crashMessage, _crashDetails,
					"Save a file to reload, or restart. The whole stack trace is in the fuse-preview terminal.");
			}
			else if (_uxErrors != null)
			{
				Show(_uxErrors.Length == 1 ? "This UX does not compile" : "This UX does not compile (" + _uxErrors.Length + " errors)",
					Join(_uxErrors, MaxLines), "",
					"The app keeps running the last UX that compiled. Fix the file and save to update it.");
			}
			else if (_diagnostics.Count > 0)
			{
				var latest = new List<string>();
				for (var i = Math.Max(0, _diagnostics.Count - MaxDiagnosticsShown); i < _diagnostics.Count; ++i)
					latest.Add(Describe(_diagnostics[i]));

				Show(_diagnostics.Count == 1 ? "The app reported an error" : "The app reported " + _diagnostics.Count + " errors",
					Join(latest.ToArray(), MaxLines), "",
					_diagnostics.Count > MaxDiagnosticsShown
						? "Showing the latest " + MaxDiagnosticsShown + ". All of them are in the fuse-preview terminal."
						: "This is also in the fuse-preview terminal.");
			}

			SetStyle(info);
			PreviewApp.UpdateErrorOverlay();
		}

		// Blue for news, red for errors.
		void SetStyle(bool info)
		{
			Card.Color = info ? float4(0.09f, 0.125f, 0.2f, 1) : float4(0.165f, 0.078f, 0.09f, 1);
			CardStroke.Color = info ? float4(0.357f, 0.553f, 0.937f, 1) : float4(0.898f, 0.282f, 0.302f, 1);
			Title.Color = info ? float4(0.541f, 0.706f, 1, 1) : float4(1, 0.42f, 0.42f, 1);
			RestartBackground.Color = info ? float4(0.231f, 0.435f, 0.847f, 1) : float4(0.898f, 0.282f, 0.302f, 1);
			DismissBackground.Color = info ? float4(0.165f, 0.212f, 0.314f, 1) : float4(0.29f, 0.165f, 0.18f, 1);
		}

		void Show(string title, string message, string details, string hint)
		{
			Title.Value = title;
			Message.Value = message;
			Details.Value = details ?? "";
			Details.Visibility = string.IsNullOrEmpty(details) ? Fuse.Elements.Visibility.Collapsed : Fuse.Elements.Visibility.Visible;
			Hint.Value = hint;
		}

		// "Error: message", then where it happened in the UX.
		static string Describe(Fuse.Diagnostic d)
		{
			var text = d.Message ?? "";
			if (d.Exception != null)
				text += (text.Length > 0 ? ": " : "") + d.Exception.Message;
			if (d.NearFileName != null)
				text += "\n" + d.NearFileName + ":" + d.NearLineNumber;
			return text;
		}

		static string ScriptLocation(Fuse.Scripting.ScriptException e)
		{
			if (!string.IsNullOrEmpty(e.ScriptStackTrace))
				return StackFrames(e.ScriptStackTrace);
			if (!string.IsNullOrEmpty(e.FileName))
				return e.FileName + (e.LineNumber >= 0 ? ":" + e.LineNumber : "");
			return "";
		}

		// One frame per line, without the "at " that would wrap on its own line.
		static string StackFrames(string trace)
		{
			if (string.IsNullOrEmpty(trace))
				return "";

			var frames = new List<string>();
			foreach (var line in trace.Split('\n'))
			{
				var frame = line.Trim();
				if (frame.StartsWith("at "))
					frame = frame.Substring(3);
				// JavaScriptCore writes "function@file:line:column", with nothing before @ at the top level.
				if (frame.StartsWith("@"))
					frame = frame.Substring(1);
				if (frame.Length > 0)
					frames.Add(frame);
			}
			return Join(frames.ToArray(), 6);
		}

		// At most maxLines lines, each at most MaxLineLength characters.
		static string Join(string[] lines, int maxLines)
		{
			var text = "";
			var count = Math.Min(lines.Length, maxLines);
			for (var i = 0; i < count; ++i)
			{
				var line = lines[i];
				if (line.Length > MaxLineLength)
					line = line.Substring(0, MaxLineLength) + "...";
				text += (i > 0 ? "\n" : "") + line;
			}
			if (lines.Length > count)
				text += "\n(" + (lines.Length - count) + " more)";
			return text;
		}

		static Outracks.Simulator.Client.Application PreviewApp
		{
			get { return (Outracks.Simulator.Client.Application)Uno.Application.Current; }
		}

		void Restart(object sender, Uno.EventArgs args)
		{
			PreviewApp.RestartApp();
		}

		void Dismiss(object sender, Uno.EventArgs args)
		{
			_dismissed = true;
			PreviewApp.UpdateErrorOverlay();
		}
	}
}
