using System.Threading;
using Fuse.Preview;
using Outracks;
using Outracks.Simulator.Protocol;
using Xunit;

namespace FusePreview.Tests
{
    // Console output is shared by the whole test run, so these run one at a time.
    [Collection("Console")]
	public class AppOutputTests
	{
		[Fact]
		public void VerboseOutputDoesNotFeedLogRepliesBackIntoTheLog()
		{
			var reply = new DebugLog("host", "host", "{\"next\":2,\"lines\":[\"first line\"]}");
			Assert.Equal(DebugLog.MessageType, AppOutput.Describe(reply, fromHost: true));
			Assert.Equal("app message", AppOutput.Describe(new DebugLog("app", "app", "app message\n")));
		}

		static string Printed(Action<AppOutput.FromApp> report, string waitFor = null)
		{
			var previous = Console.Out;
			var output = new StringWriter();
			Console.SetOut(output);
			try
			{
				report(new AppOutput.FromApp());
				if (waitFor == null)
					Thread.Sleep(1500);
				else
				{
					var until = DateTime.UtcNow.AddSeconds(15);
					while (DateTime.UtcNow < until && !output.ToString().Contains(waitFor))
						Thread.Sleep(50);
				}
				return output.ToString();
			}
			finally
			{
				Console.SetOut(previous);
			}
		}

		// What one app's messages print, to stdout and to stderr.
		static (string Out, string Error) PrintedBoth(Action<AppOutput.FromApp> report)
		{
			var previousOut = Console.Out;
			var previousError = Console.Error;
			var output = new StringWriter();
			var error = new StringWriter();
			Console.SetOut(output);
			Console.SetError(error);
			try
			{
				report(new AppOutput.FromApp());
				return (output.ToString(), error.ToString());
			}
			finally
			{
				Console.SetOut(previousOut);
				Console.SetError(previousError);
			}
		}

		static IBinaryMessage Wire(IBinaryMessage message)
		{
			// As the host gets it: read off the wire, still raw.
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
					message.WriteTo(writer);
				stream.Position = 0;
				using (var reader = new BinaryReader(stream))
					return BinaryMessage.ReadFrom(reader);
			}
		}

		static IBinaryMessage Warning(int id) =>
			Wire(new Diagnostic("d", "phone", "{events} not found", "Warning: {events} not found in data context", null, 0, 0, id));

		[Fact]
		public void AWarningTakenBackIsNotPrinted()
		{
			var printed = Printed(app =>
			{
				app.Report(Warning(7));
				app.Report(Wire(new DismissDiagnostic("d", "phone", 7)));
			});
			Assert.DoesNotContain("not found", printed);
		}

		[Fact]
		public void AWarningThatStaysIsPrinted()
		{
			var text = "App: Warning: {events} not found in data context";
			var printed = Printed(app => app.Report(Warning(8)), text);
			Assert.Contains(text, printed);
		}

		[Fact]
		public void LoggedErrorsGoToStderr()
		{
			var printed = PrintedBoth(app =>
			{
				app.Report(Wire(new DebugLog("d", "phone", "hello")));
				app.Report(Wire(new DebugLog("d", "phone", "Warning: careful")));
				app.Report(Wire(new DebugLog("d", "phone", "Error: broken")));
			});
			Assert.Contains("App: hello", printed.Out);
			Assert.Contains("App: Warning: careful", printed.Out);
			Assert.Contains("App: Error: broken", printed.Error);
			Assert.DoesNotContain("broken", printed.Out);
		}

		[Fact]
		public void AnExceptionLoggedAsAnErrorIsNotPrintedTwice()
		{
			var printed = PrintedBoth(app =>
			{
				app.Report(Wire(new DebugLog("d", "phone", "Error: Fuse.Scripting.ScriptException: x is not defined\n  at MainView.ux:3")));
				app.Report(Wire(new UnhandledException("d", "phone", "x is not defined", "", "Fuse.Scripting.ScriptException")));
			});
			Assert.Equal(2, printed.Error.Split("x is not defined").Length);
		}
	}
}
