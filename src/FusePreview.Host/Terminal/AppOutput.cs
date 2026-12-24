using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Outracks;
using Outracks.Simulator;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// What the terminal shows about the UX compiler's results and about what the apps log,
	// report and throw. One per preview; every connected app compiles the same UX, so the same
	// issues come in once per app and are printed once.
	sealed class AppOutput
	{
		readonly string _projectDir;
		readonly object _lock = new object();
		string _lastReport;
		DateTime _lastReportTime;

		public AppOutput(string projectPath)
		{
			_projectDir = Path.GetDirectoryName(projectPath);
		}

		// Prints the issues of one UX compile. When the UX does not compile, returns the
		// message telling the app why, otherwise null.
		public UxCompileFailed ReportCompile(bool success, IEnumerable<BuildIssueDetected> issues)
		{
			var lines = issues
				.Where(i => i.Severity != BuildIssueType.Message)
				.Select(FormatIssue)
				.Distinct()
				.ToArray();

			if (success)
			{
				if (lines.Length > 0)
					ReportOnce(string.Join(Environment.NewLine, lines), error: false);
				return null;
			}

			if (lines.Length == 0)
				lines = new[] { "The UX did not compile, and the compiler gave no reason. Run with -v for details." };

			ReportOnce("The UX did not compile:" + Environment.NewLine + "  "
				+ string.Join(Environment.NewLine + "  ", lines), error: true);
			return new UxCompileFailed(lines);
		}

		// "MainView.ux:12: error: ...", with the path relative to the project.
		public string FormatIssue(BuildIssueDetected issue)
		{
			var severity = issue.Severity == BuildIssueType.Warning ? "warning" : "error";
			if (!issue.Source.HasValue || string.IsNullOrEmpty(issue.Source.Value.File))
				return severity + ": " + issue.Message;

			var source = issue.Source.Value;
			var relative = Path.GetRelativePath(_projectDir, source.File);
			var file = relative.StartsWith("..") ? source.File : relative;
			var line = source.Location.HasValue ? ":" + source.Location.Value.Line : "";
			return file + line + ": " + severity + ": " + issue.Message;
		}

		void ReportOnce(string text, bool error)
		{
			lock (_lock)
			{
				var now = DateTime.UtcNow;
				if (text == _lastReport && now - _lastReportTime < TimeSpan.FromSeconds(3))
					return;
				_lastReport = text;
				_lastReportTime = now;
			}

			if (error)
				PreviewLog.Error(text);
			else
				PreviewLog.Info(text);
		}

		// Prints what one app sends. Messages read off the wire are still raw, so this parses the
		// ones worth showing: what the app logs, reports and throws; the rest is protocol.
		public sealed class FromApp
		{
			// Fuse logs an unhandled exception (with more detail, e.g. where in the JavaScript)
			// just before the app reports it, so a report repeating the last log line is not
			// printed.
			string _lastLog;

			// Warnings Fuse takes back a moment later are part of starting up, e.g. a binding
			// looked up before the JavaScript has run ("{events} not found in data context"),
			// so a warning is printed only if it is still there after a second.
			static readonly TimeSpan WarningDelay = TimeSpan.FromSeconds(1);
			readonly Dictionary<int, string> _pending = new Dictionary<int, string>();

			void PrintUnlessDismissed(int id, string text)
			{
				lock (_pending)
					_pending[id] = text;

				System.Threading.Tasks.Task.Delay(WarningDelay).ContinueWith(_ =>
				{
					lock (_pending)
					{
						if (!_pending.TryGetValue(id, out var pending) || pending != text)
							return;
						_pending.Remove(id);
					}
					PreviewLog.Info(text);
				});
			}

			public void Report(IBinaryMessage message)
			{
				var unhandled = message.TryParse(UnhandledException.MessageType, UnhandledException.ReadDataFrom);
				if (unhandled.HasValue)
				{
					var e = unhandled.Value;
					var alreadyLogged = _lastLog != null && _lastLog.StartsWith(e.ExceptionType + ": " + e.Message);
					_lastLog = null;
					if (!alreadyLogged)
						PreviewLog.Error("App: " + Describe(e));
					return;
				}

				// Fuse.Diagnostics reports, e.g. a failed binding or a JavaScript error. Details is
				// the whole report, starting with its kind ("Error: ...", "Warning: ...").
				var diagnostic = message.TryParse(Diagnostic.MessageType, Diagnostic.ReadDataFrom);
				if (diagnostic.HasValue)
				{
					var text = "App: " + (diagnostic.Value.Details ?? diagnostic.Value.Message).Replace("\t", "  ").TrimEnd();
					if (text.StartsWith("App: Error") || text.StartsWith("App: InternalError"))
						PreviewLog.Error(text);
					else
						PrintUnlessDismissed(diagnostic.Value.DiagnosticId, text);
					return;
				}

				var dismissed = message.TryParse(DismissDiagnostic.MessageType, DismissDiagnostic.ReadDataFrom);
				if (dismissed.HasValue)
				{
					lock (_pending)
						_pending.Remove(dismissed.Value.DiagnosticId);
					return;
				}

				var log = message.TryParse(DebugLog.MessageType, DebugLog.ReadDataFrom);
				if (log.HasValue)
				{
					var text = Describe(log.Value);
					_lastLog = WithoutLevel(text);
					if (text.StartsWith("Error: "))
						PreviewLog.Error("App: " + text);
					else
						PreviewLog.Info("App: " + text);
					return;
				}

				PreviewLog.Debug("client message: " + message.Type);
			}
		}

		// Apps label warnings and errors they log ("Error: ..."); the unhandled exception
		// they report afterwards repeats the text without the label.
		static string WithoutLevel(string text)
		{
			foreach (var label in new[] { "Error: ", "Warning: " })
				if (text.StartsWith(label))
					return text.Substring(label.Length);
			return text;
		}

		// A message in a line or a few, for the terminal and -v.
		public static string Describe(IBinaryMessage message, bool fromHost = false)
		{
			if (message is UnhandledException unhandled)
				return unhandled.ExceptionType + ": " + unhandled.Message
					+ Environment.NewLine + unhandled.StackTrace;

			// The host also uses DebugLog to carry tool replies, including the log itself.
			// Printing that payload would recursively include each reply in the next one.
			if (!fromHost && message is DebugLog log)
				return log.Message.Trim();

			return message.Type;
		}
	}
}
