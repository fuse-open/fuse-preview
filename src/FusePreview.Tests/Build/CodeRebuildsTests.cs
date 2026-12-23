using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Fuse.Preview;
using Outracks.Simulator;
using Xunit;

namespace FusePreview.Tests
{
	// Which saves build the app again, and which only do after a build that failed for UX.
	[Collection("Console")]
	public class CodeRebuildsTests : IDisposable
	{
		static readonly string Dir = Path.Combine(Path.GetTempPath(), "App");
		static readonly string Project = Path.Combine(Dir, "App.unoproj");
		static readonly string Code = Path.Combine(Dir, "Clock.uno");
		static readonly string MainView = Path.Combine(Dir, "MainView.ux");
		static readonly string Summary = Path.Combine(Dir, "Summary.ux");
		static readonly string Generated = Path.Combine(Dir, "build", "preview", "desktop", "cache", "ux", "MainView.g.uno");

		// Builds that fail for these files in turn, and then succeed.
		sealed class Builds : IAppBuilds
		{
			readonly Queue<string> _failures;
			public Action During;
			public int Count;

			public Builds(params string[] failures)
			{
				_failures = new Queue<string>(failures);
			}

			public bool NoneSucceeded => false;
			public bool Launches => true;

			public bool Rebuild(Action<BuildIssueDetected> onIssue, Action onAllBuilt)
			{
				Count++;
				During?.Invoke();
				During = null;
				if (!_failures.TryDequeue(out var file))
				{
					onAllBuilt();
					return true;
				}
				onIssue(new BuildIssueDetected(BuildIssueType.Error, "Data type not found: Summary",
					new SourceReference(file, new TextPosition(new LineNumber(4), new CharacterNumber(1)))));
				return false;
			}
		}

		readonly AutoResetEvent _ended = new AutoResetEvent(false);
		CodeRebuilds _rebuilds;

		public void Dispose() => _rebuilds.Dispose();

		void Start(Builds builds)
		{
			_rebuilds = new CodeRebuilds(builds, new AppOutput(Project), Project, _ => { });
			_rebuilds.Ended.Subscribe(_ => _ended.Set());
		}

		void Save(string file)
		{
			_rebuilds.Request(new[] { file });
			Assert.True(_ended.WaitOne(TimeSpan.FromSeconds(10)));
		}

		public static TheoryData<string> UxFiles => new TheoryData<string> { MainView, Generated };

		[Theory]
		[MemberData(nameof(UxFiles))]
		public void AnyFileCountsAfterABuildThatFailedForUx(string failing)
		{
			var builds = new Builds(failing);
			Start(builds);
			Assert.False(_rebuilds.AnyFileCounts);

			Save(Project);
			Assert.True(_rebuilds.AnyFileCounts);

			Save(Summary);
			Assert.Equal(2, builds.Count);
			Assert.False(_rebuilds.AnyFileCounts);
		}

		[Fact]
		public void UxSavedDuringABuildThatFailsForUxBuildsAgain()
		{
			var builds = new Builds(MainView);
			Start(builds);
			builds.During = () =>
			{
				Assert.True(_rebuilds.AnyFileCounts);
				_rebuilds.Request(new[] { Summary });
			};

			Save(Project);
			Assert.Equal(2, builds.Count);
			Assert.False(_rebuilds.AnyFileCounts);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void ABuildAskedForDuringAnotherOneIsDone(bool uxFirst)
		{
			var builds = new Builds();
			Start(builds);
			builds.During = () =>
			{
				if (uxFirst)
					_rebuilds.Request(new[] { Summary });
				_rebuilds.Request(new string[0]);
				if (!uxFirst)
					_rebuilds.Request(new[] { Summary });
			};

			Save(Code);
			Assert.Equal(2, builds.Count);
		}

		[Theory]
		[InlineData(true)]
		[InlineData(false)]
		public void UxSavedDuringAnotherBuildDoesNot(bool succeeds)
		{
			var builds = succeeds ? new Builds() : new Builds(Code);
			Start(builds);
			builds.During = () => _rebuilds.Request(new[] { Summary });

			Save(Code);
			Assert.Equal(1, builds.Count);
			Assert.False(_rebuilds.AnyFileCounts);
		}
	}
}
