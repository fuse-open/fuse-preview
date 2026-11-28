using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Fuse.Preview;
using FusePreview.Cli;
using Outracks;
using Outracks.Simulator.Protocol;
using Xunit;

namespace FusePreview.Tests
{
	// 'fuse-preview highlight' and 'fuse-preview design': their arguments, how the host matches
	// the file and answers, and the client that talks to the host.
	public class ControlTests : IDisposable
	{
		readonly string _dir = TempDir.Create();

		public void Dispose() => Directory.Delete(_dir, true);

		string Project => Path.Combine(_dir, "App.unoproj");

		static ControlOptions Parse(params string[] args) => ControlOptions.Parse(args);

		static string ParseError(params string[] args) =>
			Assert.Throws<UsageException>(() => ControlOptions.Parse(args)).Message;

		[Fact]
		public void ControlCommandsComeBeforeTargets()
		{
			Assert.True(ControlOptions.IsControlCommand(new[] { "highlight", "MainView.ux:3" }));
			Assert.True(ControlOptions.IsControlCommand(new[] { "design", "on" }));
			Assert.False(ControlOptions.IsControlCommand(new[] { "android" }));
			Assert.False(ControlOptions.IsControlCommand(new string[0]));
		}

		[Fact]
		public void HighlightTakesAFileAndLine()
		{
			var o = Parse("highlight", "Pages/Home.ux:12");
			Assert.Equal(ControlOptions.Highlight, o.Command);
			Assert.Equal("Pages/Home.ux", o.File);
			Assert.Equal(12, o.Line);
			Assert.False(o.Clear);
			Assert.Null(o.Project);
		}

		[Fact]
		public void HighlightTakesAProject()
		{
			var o = Parse("highlight", "MainView.ux:1", "app");
			Assert.Equal("MainView.ux", o.File);
			Assert.Equal("app", o.Project);
		}

		[Theory]
		[InlineData(@"C:\app\MainView.ux:12", @"C:\app\MainView.ux", 12)]
		[InlineData(@"C:\app\MainView.ux:12:5", @"C:\app\MainView.ux", 12)]
		[InlineData("MainView.ux:7:1", "MainView.ux", 7)]
		[InlineData("/Users/me/My App/MainView.ux:40", "/Users/me/My App/MainView.ux", 40)]
		public void TheLineIsAfterTheLastColon(string location, string file, int line)
		{
			Assert.True(ControlOptions.TryParseLocation(location, out var parsedFile, out var parsedLine));
			Assert.Equal(file, parsedFile);
			Assert.Equal(line, parsedLine);
		}

		[Theory]
		[InlineData(@"C:\app\MainView.ux")]
		[InlineData("MainView.ux")]
		[InlineData("MainView.ux:0")]
		[InlineData("MainView.ux:-3")]
		[InlineData("MainView.ux:x")]
		[InlineData(":12")]
		public void BadLocations(string location)
		{
			Assert.False(ControlOptions.TryParseLocation(location, out _, out _));
		}

		[Fact]
		public void HighlightNeedsALocation()
		{
			Assert.Contains("expects <file>:<line>", ParseError("highlight"));
			Assert.Contains("'MainView.ux'", ParseError("highlight", "MainView.ux"));
			Assert.Contains("Unknown option '--port'", ParseError("highlight", "--port", "1"));
			Assert.Contains("one project at most", ParseError("highlight", "MainView.ux:1", "a", "b"));
		}

		[Fact]
		public void DebuggingAidsAreOnOrOff()
		{
			Assert.True(Parse("bounds", "on").DesignOn);
			Assert.True(Parse("network", "off").IsTool);
			Assert.Contains("'perf' expects on or off", ParseError("perf"));
			Assert.False(Parse("stats").IsTool);

			Assert.True(Tools.Parse("triggers-on", out var tool, out var on));
			Assert.Equal(("triggers", true), (tool, on));
			Assert.False(Tools.Parse("design-on", out _, out _));
		}

		[Fact]
		public void AToolTurnsOnForTheApps()
		{
			var design = new FakeDesign();
			var answer = Answer(Control(design).Handle(new PreviewCommand("bounds-on")));
			Assert.True(answer.Done);
			Assert.Equal("Layout bounds on for 1 app", answer.Text);
			Assert.Equal(("bounds", true), Assert.Single(design.Tools));
		}

		[Fact]
		public void TreeInspectAndJs()
		{
			var tree = Parse("tree", "--all", "--json", "app");
			Assert.True(tree.All && tree.Json);
			Assert.Equal("app", tree.Project);

			Assert.Equal("0/2/1", Parse("inspect", "0/2/1").TreePath);
			var atLine = Parse("inspect", "Pages/Home.ux:30");
			Assert.Equal(("Pages/Home.ux", 30), (atLine.File, atLine.Line));
			Assert.Contains("expects", ParseError("inspect"));
			Assert.Contains("place in the tree", ParseError("inspect", "Home"));

			// All of js's arguments are code, even ones that look like options or a project.
			var js = Parse("js", "count.value", "-", "1", "--project", "app");
			Assert.Equal("count.value - 1", js.Code);
			Assert.Equal("app", js.Project);
			Assert.Null(Parse("js").Code);
		}

		[Fact]
		public void HighlightClear()
		{
			var o = Parse("highlight", "--clear");
			Assert.True(o.Clear);
			Assert.Null(o.File);
			Assert.Null(o.Project);

			Assert.Equal("app", Parse("highlight", "--clear", "app").Project);
			Assert.Contains("takes no <file>:<line>", ParseError("highlight", "--clear", "MainView.ux:3"));
			Assert.Contains("takes no <file>:<line>", ParseError("highlight", "MainView.ux:3", "--clear"));
			Assert.Equal(@"C:\app", Parse("highlight", "--clear", @"C:\app").Project);
		}

		[Fact]
		public void Design()
		{
			Assert.True(Parse("design", "on").DesignOn);
			Assert.False(Parse("design", "off").DesignOn);
			Assert.Equal("app", Parse("design", "on", "app").Project);
			Assert.Contains("expects on or off", ParseError("design"));
			Assert.Contains("expects on or off", ParseError("design", "maybe"));
			Assert.Contains("Unknown option '--clear'", ParseError("design", "--clear"));
		}

		[Fact]
		public void UxFilesIgnoreCaseOnlyWhereTheFileSystemDoes()
		{
			var files = new[] { "/Users/me/App/MainView.ux", "/Users/me/App/Pages/Home.ux" };
			Assert.Equal(files[1], UxFiles.Find("/Users/me/App/Pages/Home.ux", files, isWindows: false, ignoreCase: false));
			Assert.Null(UxFiles.Find("/users/me/app/pages/home.ux", files, isWindows: false, ignoreCase: false));
			Assert.Equal(files[1], UxFiles.Find("/users/me/app/pages/home.ux", files, isWindows: false, ignoreCase: true));
			Assert.Null(UxFiles.Find("/Users/me/App/Other.ux", files, isWindows: false, ignoreCase: true));
		}

		[Fact]
		public void UxFilesOnWindowsTakeEitherSlash()
		{
			var files = new[] { @"C:\dev\App\Pages\Home.ux" };
			Assert.Equal(files[0], UxFiles.Find(@"c:\DEV\app\pages\home.ux", files, isWindows: true, ignoreCase: true));
			Assert.Equal(files[0], UxFiles.Find("C:/dev/App/Pages/Home.ux", files, isWindows: true, ignoreCase: true));
		}

		// E.g. an editor opening /tmp/App/MainView.ux while the host compiled /private/tmp/App/MainView.ux.
		[Fact]
		public void UxFilesAreFoundThroughLinkedFolders()
		{
			var real = Directory.CreateDirectory(Path.Combine(_dir, "real")).FullName;
			var file = Path.Combine(real, "MainView.ux");
			File.WriteAllText(file, "<App />");
			var link = Path.Combine(_dir, "link");
			try
			{
				Directory.CreateSymbolicLink(link, real);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				// Windows only lets administrators and developer mode create links.
				return;
			}

			var files = new[] { file };
			var throughLink = Path.Combine(link, "MainView.ux");
			Assert.Null(UxFiles.Find(throughLink, files, UxFiles.IsWindows, UxFiles.IgnoreCase));
			Assert.Equal(file, UxFiles.FindThroughLinks(throughLink, files, UxFiles.IsWindows, UxFiles.IgnoreCase));
			Assert.Null(UxFiles.FindThroughLinks(Path.Combine(link, "Other.ux"), files, UxFiles.IsWindows, UxFiles.IgnoreCase));
		}

		// As uno's UX compiler names the elements' SourceFileName.
		[Fact]
		public void SourceFileNamesAreRelativeToTheProjectWithForwardSlashes()
		{
			Assert.Equal("MainView.ux", UxFiles.SourceFileName("/Users/me/App", "/Users/me/App/MainView.ux", isWindows: false));
			Assert.Equal("Pages/Home.ux", UxFiles.SourceFileName("/Users/me/App", "/Users/me/App/Pages/Home.ux", isWindows: false));
			Assert.Equal("Pages/Home.ux", UxFiles.SourceFileName(@"C:\dev\App", @"C:\dev\App\Pages\Home.ux", isWindows: true));
		}

		sealed class FakeDesign : IDesignState
		{
			public bool DesignMode { get; set; }
			public int Apps = 1;
			public readonly List<Highlight> Highlights = new List<Highlight>();

			public int SetDesignMode(bool on)
			{
				DesignMode = on;
				return Apps;
			}

			public int SetHighlight(Highlight highlight)
			{
				Highlights.Add(highlight);
				return Apps;
			}

			public readonly List<(string Tool, bool On)> Tools = new List<(string, bool)>();

			public int SetTool(string tool, bool on)
			{
				Tools.Add((tool, on));
				return Apps;
			}
		}

		PreviewControl Control(FakeDesign design, List<string> log = null) =>
			new PreviewControl(design, Project,
				() => new[] { Path.Combine(_dir, "MainView.ux"), Path.Combine(_dir, "Pages", "Home.ux") },
				line => log?.Add(line));

		static (bool Done, string Text) Answer(IBinaryMessage reply)
		{
			var log = reply.TryParse(DebugLog.MessageType, DebugLog.ReadDataFrom);
			if (log.HasValue)
				return (true, log.Value.Message);
			var error = reply.TryParse(Error.MessageType, Error.ReadDataFrom);
			Assert.Equal(PreviewControl.FailedType, error.Value.Exception.Type.FullName);
			return (false, error.Value.Exception.Message);
		}

		[Fact]
		public void AHighlightGoesToTheAppsAsTheElementsNameTheirFile()
		{
			var design = new FakeDesign { DesignMode = true, Apps = 2 };
			var answer = Answer(Control(design).Handle(new Highlight(Path.Combine(_dir, "Pages", "Home.ux"), 12)));

			Assert.True(answer.Done);
			Assert.Equal("Highlighted Pages/Home.ux:12 on 2 apps", answer.Text);
			Assert.Equal("Pages/Home.ux", design.Highlights.Single().File);
			Assert.Equal(12, design.Highlights.Single().Line);
		}

		[Fact]
		public void AHighlightOutOfDesignModeIsKeptForLater()
		{
			var design = new FakeDesign();
			var answer = Answer(Control(design).Handle(new Highlight(Path.Combine(_dir, "MainView.ux"), 3)));

			Assert.True(answer.Done);
			Assert.Contains("Design mode is off", answer.Text);
			Assert.Contains("fuse-preview design on", answer.Text);
			Assert.Equal("MainView.ux", design.Highlights.Single().File);
		}

		[Fact]
		public void FilesOutsideTheProjectAreNotHighlighted()
		{
			var design = new FakeDesign { DesignMode = true };
			var answer = Answer(Control(design).Handle(new Highlight(Path.Combine(_dir, "Other.ux"), 3)));

			Assert.False(answer.Done);
			Assert.Contains("is not one of the project's UX files", answer.Text);
			Assert.Empty(design.Highlights);
		}

		[Fact]
		public void HighlightsNeedAFullPathAndALine()
		{
			var design = new FakeDesign { DesignMode = true };
			Assert.Contains("not a full path", Answer(Control(design).Handle(new Highlight("MainView.ux", 3))).Text);
			Assert.Contains("lines start at 1", Answer(Control(design).Handle(new Highlight(Path.Combine(_dir, "MainView.ux"), 0))).Text);
			Assert.Empty(design.Highlights);
		}

		[Fact]
		public void TheCaseOfTheFileCountsWhereTheFileSystemSaysSo()
		{
			var design = new FakeDesign { DesignMode = true };
			var answer = Answer(Control(design).Handle(new Highlight(Path.Combine(_dir, "mainview.ux"), 3)));
			Assert.Equal(UxFiles.IgnoreCase, answer.Done);
		}

		[Fact]
		public void ClearingTheHighlight()
		{
			var design = new FakeDesign { DesignMode = true };
			var answer = Answer(Control(design).Handle(new Highlight("", 0)));
			Assert.True(answer.Done);
			Assert.True(design.Highlights.Single().IsClear);
		}

		[Fact]
		public void DesignModeOnAndOff()
		{
			var design = new FakeDesign { Apps = 0 };
			var log = new List<string>();
			var control = Control(design, log);

			var on = Answer(control.Handle(new PreviewCommand(PreviewCommand.DesignOn)));
			Assert.True(design.DesignMode);
			Assert.Contains("apps that connect start in design mode", on.Text);

			var off = Answer(control.Handle(new PreviewCommand(PreviewCommand.DesignOff)));
			Assert.False(design.DesignMode);
			Assert.Equal("Design mode is off", off.Text);
			Assert.Equal(2, log.Count);
		}

		// Read once per connection, and again for a file that is not among them, e.g. a new one.
		[Fact]
		public void TheUxFilesAreReadAgainOnlyForAFileNotAmongThem()
		{
			var design = new FakeDesign { DesignMode = true };
			var files = new List<string> { Path.Combine(_dir, "MainView.ux") };
			var reads = 0;
			var control = new PreviewControl(design, Project, () => { reads++; return files.ToList(); }, _ => { });

			Assert.True(Answer(control.Handle(new Highlight(Path.Combine(_dir, "MainView.ux"), 1))).Done);
			Assert.True(Answer(control.Handle(new Highlight(Path.Combine(_dir, "MainView.ux"), 2))).Done);
			Assert.Equal(1, reads);

			files.Add(Path.Combine(_dir, "New.ux"));
			Assert.True(Answer(control.Handle(new Highlight(Path.Combine(_dir, "New.ux"), 1))).Done);
			Assert.Equal(2, reads);

			Assert.True(Answer(control.Handle(new Highlight(Path.Combine(_dir, "New.ux"), 2))).Done);
			Assert.Equal(2, reads);
		}

		[Fact]
		public void OtherCommandsAreRefused()
		{
			var answer = Answer(Control(new FakeDesign()).Handle(new PreviewCommand(PreviewCommand.Restart)));
			Assert.False(answer.Done);
			Assert.Contains("'restart'", answer.Text);
		}

		void WritePreviewFiles(int port)
		{
			PreviewConnection.TokenFor(Project);
			File.WriteAllText(PreviewConnection.HostFileFor(Project), port.ToString());
		}

		[Fact]
		public void NoPreviewWithoutTheHostFile()
		{
			PreviewConnection.TokenFor(Project);
			var e = Assert.Throws<PreviewControlException>(() => PreviewControlClient.Connect(Project));
			Assert.Contains("No preview is running", e.Message);
		}

		[Fact]
		public void NoPreviewWhenTheHostFileIsStale()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			var port = ((IPEndPoint)listener.LocalEndpoint).Port;
			listener.Stop();
			WritePreviewFiles(port);

			var e = Assert.Throws<PreviewControlException>(() => PreviewControlClient.Connect(Project));
			Assert.Contains("No preview is running", e.Message);
		}

		// A host that checks the hello and answers each message, refusing highlights of Bad.ux.
		[Fact]
		public void TheClientSaysHelloAndSendsSeveralCommandsOnOneConnection()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			WritePreviewFiles(((IPEndPoint)listener.LocalEndpoint).Port);
			var token = PreviewConnection.TokenFor(Project);
			Hello hello = null;

			var host = new Thread(() =>
			{
				using (var client = listener.AcceptTcpClient())
				using (var stream = client.GetStream())
				using (var reader = new BinaryReader(stream))
				using (var writer = new BinaryWriter(stream))
				{
					hello = BinaryMessage.ReadFrom(reader, maxLength: 4096).TryParse(Hello.MessageType, Hello.ReadDataFrom).Value;
					new DebugLog("host", "host", "connected").WriteTo(writer);
					writer.Flush();
					try
					{
						while (true)
						{
							var message = BinaryMessage.ReadFrom(reader);
							var highlight = message.TryParse(Highlight.MessageType, Highlight.ReadDataFrom);
							IBinaryMessage reply = highlight.HasValue && highlight.Value.File.EndsWith("Bad.ux")
								? new Error(new ExceptionInfo(Outracks.Simulator.Bytecode.TypeName.Parse(PreviewControl.FailedType), "not a UX file", "", Outracks.Simulator.ImmutableList<ExceptionInfo>.Empty))
								: new DebugLog("host", "host", "did " + message.Type);
							reply.WriteTo(writer);
							writer.Flush();
						}
					}
					catch (EndOfStreamException) { }
					catch (IOException) { }
				}
			});
			host.Start();

			try
			{
				using (var client = PreviewControlClient.Connect(Project))
				{
					var highlight = client.Highlight(Path.Combine(_dir, "MainView.ux"), 3);
					Assert.True(highlight.Succeeded);
					Assert.Equal("did Highlight", highlight.Message);

					var bad = client.Highlight(Path.Combine(_dir, "Bad.ux"), 3);
					Assert.False(bad.Succeeded);
					Assert.Equal("not a UX file", bad.Message);
					Assert.True(client.IsConnected);

					Assert.Equal("did PreviewCommand", client.SetDesignMode(true).Message);
				}

				Assert.True(host.Join(TimeSpan.FromSeconds(10)));
				Assert.Equal(Hello.ControlRole, hello.Role);
				Assert.Equal(Hello.CurrentProtocol, hello.Protocol);
				Assert.Equal(token, hello.Token);
			}
			finally
			{
				listener.Stop();
			}
		}

		// The host answers a refused hello with an error and closes; the client says why at once.
		[Fact]
		public void ARefusedHelloIsReportedWhenConnecting()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			WritePreviewFiles(((IPEndPoint)listener.LocalEndpoint).Port);

			var host = new Thread(() =>
			{
				using (var client = listener.AcceptTcpClient())
				using (var stream = client.GetStream())
				using (var reader = new BinaryReader(stream))
				using (var writer = new BinaryWriter(stream))
				{
					BinaryMessage.ReadFrom(reader, maxLength: 4096);
					new Error(new ExceptionInfo(Outracks.Simulator.Bytecode.TypeName.Parse(Hello.RefusedType), "another version", "", Outracks.Simulator.ImmutableList<ExceptionInfo>.Empty)).WriteTo(writer);
					writer.Flush();
				}
			});
			host.Start();

			try
			{
				var e = Assert.Throws<PreviewControlException>(() => PreviewControlClient.Connect(Project));
				Assert.Equal("another version", e.Message);
				Assert.True(host.Join(TimeSpan.FromSeconds(10)));
			}
			finally
			{
				listener.Stop();
			}
		}

		// E.g. another program got the port of a preview that stopped without removing .host.
		[Fact]
		public void APortThatNeverAnswersIsReportedWhenConnecting()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			WritePreviewFiles(((IPEndPoint)listener.LocalEndpoint).Port);

			try
			{
				var e = Assert.Throws<PreviewControlException>(() => PreviewControlClient.Connect(Project, TimeSpan.FromMilliseconds(500)));
				Assert.Contains("is answering on port", e.Message);
			}
			finally
			{
				listener.Stop();
			}
		}

		// A subscribed client gets what the host sends until the host closes the connection.
		[Fact]
		public void ASubscribedClientReadsEventsUntilThePreviewStops()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			WritePreviewFiles(((IPEndPoint)listener.LocalEndpoint).Port);
			string command = null;

			var host = new Thread(() =>
			{
				using (var client = listener.AcceptTcpClient())
				using (var stream = client.GetStream())
				using (var reader = new BinaryReader(stream))
				using (var writer = new BinaryWriter(stream))
				{
					BinaryMessage.ReadFrom(reader, maxLength: 4096);
					new DebugLog("host", "host", "connected").WriteTo(writer);
					command = BinaryMessage.ReadFrom(reader).TryParse(PreviewCommand.MessageType, PreviewCommand.ReadDataFrom).Value.Name;
					new DebugLog("host", "host", "subscribed").WriteTo(writer);
					new ProjectIssues(new[] { new ProjectIssue("/p/MainView.ux", 3, 5, true, "Bad") }).WriteTo(writer);
					new SourceShown("/p/MainView.ux", 7, "Text").WriteTo(writer);
					writer.Flush();
				}
			});
			host.Start();

			try
			{
				using (var client = PreviewControlClient.Connect(Project))
				{
					client.Subscribe();
					var issues = client.ReadEvent().TryParse(ProjectIssues.MessageType, ProjectIssues.ReadDataFrom).Value;
					Assert.Equal(new ProjectIssue("/p/MainView.ux", 3, 5, true, "Bad"), Assert.Single(issues.Issues));
					var shown = client.ReadEvent().TryParse(SourceShown.MessageType, SourceShown.ReadDataFrom).Value;
					Assert.Equal(("/p/MainView.ux", 7, "Text"), (shown.File, shown.Line, shown.Name));
					Assert.Throws<PreviewControlException>(() => client.ReadEvent());
				}
				Assert.True(host.Join(TimeSpan.FromSeconds(10)));
				Assert.Equal(PreviewCommand.Subscribe, command);
			}
			finally
			{
				listener.Stop();
			}
		}
	}
}
