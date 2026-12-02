using Outracks;
using Outracks.Simulator;
using Outracks.Simulator.Bytecode;
using Outracks.Simulator.Protocol;
using Xunit;

namespace FusePreview.Tests
{
    // The host writes these and the device reads them with the same shared sources, so a
    // round trip on the host checks that writing and reading agree. The framing in
    // BinaryMessage has a separate device copy; the expected bytes pin its layout.
    public class WireFormatTests
	{
		static T RoundTrip<T>(Action<BinaryWriter> write, Func<BinaryReader, T> read)
		{
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
					write(writer);

				stream.Position = 0;
				using (var reader = new BinaryReader(stream))
				{
					var result = read(reader);
					Assert.Equal(stream.Length, stream.Position);
					return result;
				}
			}
		}

		[Fact]
		public void MessageFraming()
		{
			var message = new DebugLog("device-id", "Pixel", "hello");

			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
					message.WriteTo(writer);

				// Type as a string, then the payload length as an int, then the payload.
				stream.Position = 0;
				using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
				{
					Assert.Equal(DebugLog.MessageType, reader.ReadString());
					var length = reader.ReadInt32();
					Assert.Equal(stream.Length - stream.Position, length);
				}

				stream.Position = 0;
				using (var reader = new BinaryReader(stream))
				{
					var raw = BinaryMessage.ReadFrom(reader);
					var parsed = raw.TryParse(DebugLog.MessageType, DebugLog.ReadDataFrom);
					Assert.True(parsed.HasValue);
					Assert.Equal("hello", parsed.Value.Message);
					Assert.Equal("Pixel", parsed.Value.DeviceName);
				}
			}
		}

		[Fact]
		public void UxCompileFailedKeepsEveryIssue()
		{
			var issues = new[] { "MainView.ux:3: error: 'Text' does not have a property called 'Colr'.", "error: second" };
			var parsed = RoundTrip(new UxCompileFailed(issues).WriteDataTo, UxCompileFailed.ReadDataFrom);
			Assert.Equal(issues, parsed.Issues);
		}

		[Fact]
		public void ElementSelectedKeepsThePathAndReadsOlderAppsWithout()
		{
			var parsed = RoundTrip(new ElementSelected("Pages/Home.ux", 9, "5/2/0").WriteDataTo, ElementSelected.ReadDataFrom);
			Assert.Equal(("Pages/Home.ux", 9, "5/2/0"), (parsed.File, parsed.Line, parsed.Path));

			// As apps before the path wrote it.
			var older = RoundTrip(w => { w.Write("Pages/Home.ux"); w.Write(9); }, ElementSelected.ReadDataFrom);
			Assert.Equal(("Pages/Home.ux", 9, ""), (older.File, older.Line, older.Path));
		}

		[Fact]
		public void AppRebuildKeepsItsStateAndLines()
		{
			var lines = new[] { "Native/Vibrate.uno:12: error: ';' expected" };
			var parsed = RoundTrip(new AppRebuild(AppRebuild.Failed, lines).WriteDataTo, AppRebuild.ReadDataFrom);
			Assert.Equal(AppRebuild.Failed, parsed.State);
			Assert.Equal(lines, parsed.Lines);
		}

		[Fact]
		public void UnhandledExceptionKeepsTheExceptionType()
		{
			var parsed = RoundTrip(
				new UnhandledException("id", "iPhone", "Can't find variable: x", null, "Fuse.Scripting.ScriptException").WriteDataTo,
				UnhandledException.ReadDataFrom);
			Assert.Equal("Fuse.Scripting.ScriptException", parsed.ExceptionType);
			Assert.Equal("Can't find variable: x", parsed.Message);
			Assert.Equal("", parsed.StackTrace);
		}

		[Fact]
		public void PreviewCommands()
		{
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
					new PreviewCommand(PreviewCommand.Restart).WriteTo(writer);

				stream.Position = 0;
				using (var reader = new BinaryReader(stream))
				{
					var parsed = BinaryMessage.ReadFrom(reader)
						.TryParse(PreviewCommand.MessageType, PreviewCommand.ReadDataFrom);
					Assert.Equal(PreviewCommand.Restart, parsed.Value.Name);
				}
			}
		}

		[Fact]
		public void ControlHelloKeepsItsRole()
		{
			var parsed = RoundTrip(new Hello(Hello.CurrentProtocol, "token", Hello.ControlRole).WriteDataTo, Hello.ReadDataFrom);
			Assert.Equal(Hello.CurrentProtocol, parsed.Protocol);
			Assert.Equal("token", parsed.Token);
			Assert.Equal(Hello.ControlRole, parsed.Role);
		}

		// Apps of protocol 2 send no role; they are apps, and are refused for their protocol.
		[Fact]
		public void OlderHellosAreApps()
		{
			var parsed = RoundTrip(w => { w.Write(2); w.Write("token"); }, Hello.ReadDataFrom);
			Assert.Equal(2, parsed.Protocol);
			Assert.Equal(Hello.AppRole, parsed.Role);
		}

		[Fact]
		public void AppQueriesAndAnswers()
		{
			var query = RoundTrip(new AppQuery(7, AppQuery.Inspect, "MainView.ux:12").WriteDataTo, AppQuery.ReadDataFrom);
			Assert.Equal((7, "inspect", "MainView.ux:12"), (query.Id, query.Kind, query.Argument));
			Assert.Equal(9, query.WithId(9).Id);

			var answer = RoundTrip(new AppAnswer(7, false, "No element").WriteDataTo, AppAnswer.ReadDataFrom);
			Assert.Equal((7, false, "No element"), (answer.Id, answer.Succeeded, answer.Text));
		}

		[Fact]
		public void Highlights()
		{
			var parsed = RoundTrip(new Highlight("Pages/Home.ux", 12).WriteDataTo, Highlight.ReadDataFrom);
			Assert.Equal("Pages/Home.ux", parsed.File);
			Assert.Equal(12, parsed.Line);
			Assert.False(parsed.IsClear);

			var named = RoundTrip(new Highlight("MyCard.ux", 1, "MyCard", 5).WriteDataTo, Highlight.ReadDataFrom);
			Assert.Equal("MyCard", named.Name);
			Assert.Equal(5, named.ClassEndLine);

			var clear = RoundTrip(new Highlight(null, 0).WriteDataTo, Highlight.ReadDataFrom);
			Assert.Equal("", clear.File);
			Assert.True(clear.IsClear);
		}

		[Fact]
		public void DesignModeCommands()
		{
			Assert.Equal(PreviewCommand.DesignOn, RoundTrip(new PreviewCommand(PreviewCommand.DesignOn).WriteDataTo, PreviewCommand.ReadDataFrom).Name);
			Assert.Equal(PreviewCommand.DesignOff, RoundTrip(new PreviewCommand(PreviewCommand.DesignOff).WriteDataTo, PreviewCommand.ReadDataFrom).Name);
		}

		[Theory]
		[InlineData("Fuse.Controls.Panel")]
		[InlineData("Uno.Collections.List<Fuse.Elements.Element>")]
		[InlineData("Fuse.Reactive.IObservable")]
		public void TypeNames(string name)
		{
			var type = TypeName.Parse(name);
			var copy = RoundTrip(w => TypeName.Write(type, w), TypeName.Read);
			Assert.Equal(type.FullName, copy.FullName);
		}

		[Theory]
		[InlineData("text")]
		[InlineData("")]
		[InlineData(null)]
		public void StringLiterals(string value)
		{
			var copy = RoundTrip(w => Expression.Write(new StringLiteral(value), w), Expression.Read);
			Assert.Equal(value, Assert.IsType<StringLiteral>(copy).StringValue);
		}

		[Fact]
		public void Optionals()
		{
			var some = RoundTrip(w => Optional.Write(w, Optional.Some("x"), (s, bw) => bw.Write(s)), r => Optional.Read(r, br => br.ReadString()));
			var none = RoundTrip(w => Optional.Write(w, Optional.None<string>(), (s, bw) => bw.Write(s)), r => Optional.Read(r, br => br.ReadString()));
			Assert.Equal("x", some.Value);
			Assert.False(none.HasValue);
		}
	}
}
