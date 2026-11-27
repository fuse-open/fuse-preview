using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Outracks;

namespace Fuse.Preview
{
	// A problem in one of the project's files, for an editor to show where it is. Line and
	// column count from 1; column 0 means the whole line.
	public sealed record ProjectIssue(string File, int Line, int Column, bool IsError, string Message);

	// To control tools that subscribed (PreviewCommand.Subscribe): every problem the preview
	// knows of in the project's files, in place of the ones sent before. Sent when they change,
	// and first when the tool subscribes.
	public sealed class ProjectIssues : IBinaryMessage
	{
		public static readonly string MessageType = "ProjectIssues";

		public string Type => MessageType;

		public IReadOnlyList<ProjectIssue> Issues { get; }

		public ProjectIssues(IReadOnlyList<ProjectIssue> issues)
		{
			Issues = issues;
		}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(Issues.Count);
			foreach (var issue in Issues)
			{
				writer.Write(issue.File);
				writer.Write(issue.Line);
				writer.Write(issue.Column);
				writer.Write(issue.IsError);
				writer.Write(issue.Message);
			}
		}

		public static ProjectIssues ReadDataFrom(BinaryReader reader)
		{
			var count = reader.ReadInt32();
			var issues = new List<ProjectIssue>(count);
			for (var i = 0; i < count; ++i)
				issues.Add(new ProjectIssue(reader.ReadString(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadBoolean(), reader.ReadString()));
			return new ProjectIssues(issues);
		}
	}

	// To control tools that subscribed: an element was tapped in design mode; an editor shows
	// the line its tag starts on. File is a full path.
	public sealed class SourceShown : IBinaryMessage
	{
		public static readonly string MessageType = "SourceShown";

		public string Type => MessageType;

		public string File { get; }
		public int Line { get; }
		public string Name { get; }

		public SourceShown(string file, int line, string name)
		{
			File = file;
			Line = line;
			Name = name;
		}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(File);
			writer.Write(Line);
			writer.Write(Name ?? "");
		}

		public static SourceShown ReadDataFrom(BinaryReader reader) =>
			new SourceShown(reader.ReadString(), reader.ReadInt32(), reader.ReadString());
	}

	// What subscribed control tools are told: the project's problems, from each source (the UX
	// compile, each build, each app), and the elements tapped in design mode. Problems outside
	// the project's files, e.g. in Fuse's own packages or generated code, are left out: an
	// editor cannot do anything about them, and the terminal shows them.
	sealed class PreviewEvents
	{
		readonly string _projectDirectory;
		readonly object _lock = new object();
		readonly Dictionary<string, IReadOnlyList<ProjectIssue>> _issues = new Dictionary<string, IReadOnlyList<ProjectIssue>>();
		readonly List<Action<IBinaryMessage>> _subscribers = new List<Action<IBinaryMessage>>();
		IReadOnlyList<ProjectIssue> _current = new ProjectIssue[0];

		public PreviewEvents(string projectPath)
		{
			_projectDirectory = Path.GetDirectoryName(Path.GetFullPath(projectPath));
		}

		// send gets the current problems first, then every change, until the result is disposed.
		// It is called under a lock, so it must only queue the message (AppSession.Send).
		public IDisposable Subscribe(Action<IBinaryMessage> send)
		{
			lock (_lock)
			{
				_subscribers.Add(send);
				send(new ProjectIssues(_current));
			}
			return new Unsubscriber(this, send);
		}

		public void SetIssues(string source, IEnumerable<BuildIssueDetected> issues) =>
			SetIssues(source, issues.Select(FromBuild).Where(i => i != null));

		// The problems from one source, in place of those it had.
		public void SetIssues(string source, IEnumerable<ProjectIssue> issues)
		{
			var inProject = issues.Where(i => IsInProject(i.File)).Distinct().ToList();
			lock (_lock)
			{
				if (inProject.Count == 0)
					_issues.Remove(source);
				else
					_issues[source] = inProject;

				var all = _issues.Values.SelectMany(i => i).Distinct()
					.OrderBy(i => i.File, StringComparer.Ordinal).ThenBy(i => i.Line).ThenBy(i => i.Column)
					.ToList();
				if (all.SequenceEqual(_current))
					return;
				_current = all;
				Send(new ProjectIssues(all));
			}
		}

		public void ShowSource(string file, int line, string name)
		{
			lock (_lock)
				Send(new SourceShown(file, line, name));
		}

		void Send(IBinaryMessage message)
		{
			foreach (var send in _subscribers)
				send(message);
		}

		static ProjectIssue FromBuild(BuildIssueDetected issue)
		{
			if (issue.Severity == BuildIssueType.Message || !issue.Source.HasValue || string.IsNullOrEmpty(issue.Source.Value.File))
				return null;
			var source = issue.Source.Value;
			var line = source.Location.HasValue ? (int)source.Location.Value.Line : 1;
			var column = source.Location.HasValue ? (int)source.Location.Value.Character : 0;
			return new ProjectIssue(Path.GetFullPath(source.File), Math.Max(line, 1), Math.Max(column, 0),
				issue.Severity != BuildIssueType.Warning, issue.Message);
		}

		// In the project's directory, but not in its build output.
		bool IsInProject(string file)
		{
			var comparison = UxFiles.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
			var relative = Path.GetRelativePath(_projectDirectory, file);
			return !Path.IsPathRooted(relative) && !relative.StartsWith("..", comparison)
				&& !relative.StartsWith("build" + Path.DirectorySeparatorChar, comparison)
				&& !relative.StartsWith(".uno" + Path.DirectorySeparatorChar, comparison);
		}

		sealed class Unsubscriber : IDisposable
		{
			readonly PreviewEvents _events;
			readonly Action<IBinaryMessage> _send;

			public Unsubscriber(PreviewEvents events, Action<IBinaryMessage> send)
			{
				_events = events;
				_send = send;
			}

			public void Dispose()
			{
				lock (_events._lock)
					_events._subscribers.Remove(_send);
			}
		}
	}
}
