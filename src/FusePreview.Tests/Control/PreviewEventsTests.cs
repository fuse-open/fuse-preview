using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fuse.Preview;
using Outracks;
using Outracks.Simulator;
using Xunit;

namespace FusePreview.Tests
{
	// The project's problems and tapped elements, as subscribed control tools (editors) get them.
	public class PreviewEventsTests
	{
		static readonly string Dir = Path.Combine(Path.GetTempPath(), "App");
		static readonly string MainView = Path.Combine(Dir, "MainView.ux");
		readonly PreviewEvents _events = new PreviewEvents(Path.Combine(Dir, "App.unoproj"));
		readonly List<IBinaryMessage> _sent = new List<IBinaryMessage>();

		static BuildIssueDetected Issue(string file, int line, BuildIssueType type = BuildIssueType.Error) =>
			new BuildIssueDetected(type, "problem at " + line,
				new SourceReference(file, new TextPosition(new LineNumber(line), new CharacterNumber(4))));

		IReadOnlyList<ProjectIssue> Last() =>
			_sent.Last().TryParse(ProjectIssues.MessageType, ProjectIssues.ReadDataFrom).Value.Issues;

		[Fact]
		public void ASubscriberGetsTheProblemsAtOnceAndWhenTheyChange()
		{
			_events.SetIssues("ux", new[] { Issue(MainView, 3) });
			using (_events.Subscribe(_sent.Add))
			{
				Assert.Equal(new ProjectIssue(MainView, 3, 4, true, "problem at 3"), Assert.Single(Last()));

				_events.SetIssues("build android", new[] { Issue(MainView, 1, BuildIssueType.Warning) });
				Assert.Equal(new[] { 1, 3 }, Last().Select(i => i.Line));
				Assert.False(Last()[0].IsError);

				// A source's problems replace its own only; the same again is not sent.
				_events.SetIssues("ux", new BuildIssueDetected[0]);
				Assert.Equal(new[] { 1 }, Last().Select(i => i.Line));
				var count = _sent.Count;
				_events.SetIssues("ux", new BuildIssueDetected[0]);
				Assert.Equal(count, _sent.Count);
			}

			_events.SetIssues("ux", new[] { Issue(MainView, 9) });
			Assert.Equal(new[] { 1 }, Last().Select(i => i.Line));
		}

		[Fact]
		public void ProblemsOutsideTheProjectsFilesAreLeftOut()
		{
			using (_events.Subscribe(_sent.Add))
				_events.SetIssues("build android", new[]
				{
					Issue(Path.Combine(Path.GetTempPath(), "fuselibs", "Panel.uno"), 1),
					Issue(Path.Combine(Dir, "build", "preview", "android", "App.g.uno"), 2),
					new BuildIssueDetected(BuildIssueType.Error, "no file", Optional.None()),
					new BuildIssueDetected(BuildIssueType.Message, "a message", new SourceReference(MainView, Optional.None())),
					Issue(Path.Combine(Dir, "Code", "Module.uno"), 5),
				});

			var issue = Assert.Single(Last());
			Assert.Equal(Path.Combine(Dir, "Code", "Module.uno"), issue.File);
		}

		[Fact]
		public void TappedElementsGoToTheSubscribers()
		{
			using (_events.Subscribe(_sent.Add))
				_events.ShowSource(MainView, 4, "Text");
			_events.ShowSource(MainView, 5, "Text");

			var shown = _sent.Select(m => m.TryParse(SourceShown.MessageType, SourceShown.ReadDataFrom)).Where(m => m.HasValue).ToList();
			Assert.Equal((MainView, 4, "Text"), (Assert.Single(shown).Value.File, shown[0].Value.Line, shown[0].Value.Name));
		}
	}
}
