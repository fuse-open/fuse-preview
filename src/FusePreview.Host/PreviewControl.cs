using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Outracks;
using Outracks.Simulator;
using Outracks.Simulator.Bytecode;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// Design mode and the highlight, kept by the host for every app (SimulatorServer). The
	// setters send them to the connected apps and return how many there are.
	interface IDesignState
	{
		bool DesignMode { get; }
		int SetDesignMode(bool on);
		int SetHighlight(Highlight highlight);
		// A debugging aid (PreviewCommand.Bounds...) on or off for every app.
		int SetTool(string tool, bool on);
	}

	// Carries out what a control tool on this machine sends, e.g. 'fuse-preview highlight' or
	// an editor, and says how it went: a DebugLog when it was done, an Error of FailedType when
	// it was not. Highlights name a UX file by the path the tool has; the apps get the name the
	// elements made from it carry.
	sealed class PreviewControl
	{
		public const string FailedType = "Fuse.Preview.ControlFailed";

		readonly IDesignState _state;
		readonly string _projectDirectory;
		readonly Func<IEnumerable<string>> _uxFiles;
		readonly Action<string> _log;

		// The project's UX files, read once per connection and again when a file is not among
		// them, so an editor that highlights on every cursor move does not load the project
		// each time. A file the project dropped may still be found; its highlight matches nothing.
		List<string> _compiled;
		IReadOnlyList<string> _resolved;

		public PreviewControl(IDesignState state, string projectPath, Action<string> log)
			: this(state, projectPath, () => UxFiles.Of(projectPath), log)
		{
		}

		/// <param name="uxFiles">The project's UX files, read on the first highlight and again when a file is not among them.</param>
		internal PreviewControl(IDesignState state, string projectPath, Func<IEnumerable<string>> uxFiles, Action<string> log)
		{
			_state = state;
			_projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath));
			_uxFiles = uxFiles;
			_log = log;
		}

		public IBinaryMessage Handle(IBinaryMessage message)
		{
			var highlight = message.TryParse(Highlight.MessageType, Highlight.ReadDataFrom);
			if (highlight.HasValue)
				return OnHighlight(highlight.Value);

			var command = message.TryParse(PreviewCommand.MessageType, PreviewCommand.ReadDataFrom);
			if (command.HasValue && command.Value.Name == PreviewCommand.DesignOn)
				return OnDesignMode(true);
			if (command.HasValue && command.Value.Name == PreviewCommand.DesignOff)
				return OnDesignMode(false);
			if (command.HasValue && Tools.Parse(command.Value.Name, out var tool, out var on))
			{
				var apps = _state.SetTool(tool, on);
				return Done(Tools.Describe(tool) + (on ? " on" : " off") + (apps == 0 ? "; no app is connected yet" : " for " + Apps(apps)));
			}

			return Failed("This fuse-preview cannot do " + message.Type
				+ (command.HasValue ? " '" + command.Value.Name + "'" : "") + "; it may be older than the tool asking.");
		}

		IBinaryMessage OnHighlight(Highlight highlight)
		{
			if (highlight.IsClear)
			{
				_state.SetHighlight(highlight);
				return Done("Cleared the highlight");
			}

			if (highlight.Line < 1)
				return Failed("Line " + highlight.Line + " is not a line of " + highlight.File + "; lines start at 1.");

			if (!Path.IsPathFullyQualified(highlight.File))
				return Failed("'" + highlight.File + "' is not a full path; the preview cannot tell which file it is.");

			var wanted = Path.GetFullPath(highlight.File);
			var loaded = false;
			if (_compiled == null)
			{
				var error = LoadUxFiles();
				if (error != null)
					return error;
				loaded = true;
			}

			var file = FindUxFile(wanted);
			if (file == null && !loaded)
			{
				var error = LoadUxFiles();
				if (error != null)
					return error;
				file = FindUxFile(wanted);
			}
			if (file == null)
				return Failed(highlight.File + " is not one of the project's UX files, so the preview has no elements from it.");

			// The element around the line, which the app finds by the line its tag starts on.
			var element = UxElement.At(file, highlight.Line);
			var line = element != null ? element.Line : highlight.Line;
			var name = UxFiles.SourceFileName(_projectDirectory, file, UxFiles.IsWindows);
			var where = name + ":" + line + (element != null ? " (" + element.Name + ")" : "");
			var apps = _state.SetHighlight(element != null
				? new Highlight(name, line, element.Name, element.ClassEndLine)
				: new Highlight(name, line));

			if (!_state.DesignMode)
				return Done("Design mode is off, so " + where + " is highlighted once it is on;"
					+ " press d in the fuse-preview terminal, or run 'fuse-preview design on'");

			return Done(apps == 0
				? "Highlighted " + where + "; no app is connected yet"
				: "Highlighted " + where + " on " + Apps(apps));
		}

		IBinaryMessage OnDesignMode(bool on)
		{
			var apps = _state.SetDesignMode(on);
			_log("Design mode " + (on ? "on" : "off") + ", set by 'fuse-preview design " + (on ? "on" : "off") + "' or an editor.");

			if (!on)
				return Done("Design mode is off");

			return Done(apps == 0
				? "Design mode is on; no app is connected yet, and apps that connect start in design mode"
				: "Design mode is on for " + Apps(apps));
		}

		// Null when the files were read, or why they could not be.
		IBinaryMessage LoadUxFiles()
		{
			try
			{
				_compiled = Full(_uxFiles()).ToList();
				_resolved = null;
				return null;
			}
			catch (Exception e)
			{
				return Failed("Could not read the project to find its UX files: " + e.Message);
			}
		}

		string FindUxFile(string wanted)
		{
			var file = UxFiles.Find(wanted, _compiled, UxFiles.IsWindows, UxFiles.IgnoreCase);
			if (file != null)
				return file;

			_resolved = _resolved ?? UxFiles.ResolveLinks(_compiled);
			return UxFiles.FindThroughLinks(wanted, _compiled, _resolved, UxFiles.IsWindows, UxFiles.IgnoreCase);
		}

		// Paths as the UX compiler sees them, with '..' and the like resolved.
		static IEnumerable<string> Full(IEnumerable<string> paths)
		{
			foreach (var path in paths)
				yield return Path.GetFullPath(path);
		}

		internal static string Apps(int count) => count + (count == 1 ? " app" : " apps");

		static IBinaryMessage Done(string text) => new DebugLog("host", "host", text);

		internal static IBinaryMessage Failed(string text) =>
			new Error(new ExceptionInfo(TypeName.Parse(FailedType), text, "", ImmutableList<ExceptionInfo>.Empty));
	}
}
