using System;
using System.IO;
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
		static string Printed(Action<AppOutput.FromApp> report)
		{
			var previous = Console.Out;
			var output = new StringWriter();
			Console.SetOut(output);
			try
			{
				report(new AppOutput.FromApp());
				Thread.Sleep(1500);
				return output.ToString();
			}
			finally
			{
				Console.SetOut(previous);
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
			var printed = Printed(app => app.Report(Warning(8)));
			Assert.Contains("App: Warning: {events} not found in data context", printed);
		}
	}
}
