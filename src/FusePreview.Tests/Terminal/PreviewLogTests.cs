using System.Linq;
using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
	// What PreviewLog prints and keeps; it prints to the console, which AppOutputTests capture.
	[Collection("Console")]
	public class PreviewLogTests
	{
		const string Url = "http://127.0.0.1:12126/";
		const string Linked = "\u001b]8;;" + Url + "\u001b\\" + Url + "\u001b]8;;\u001b\\";

		[Fact]
		public void LinksAreKeptAsTheirText()
		{
			Assert.Equal("Dashboard: " + Url, PreviewLog.WithoutLinks("Dashboard: " + Linked));
			Assert.Equal("no link here", PreviewLog.WithoutLinks("no link here"));

			PreviewLog.Info("Dashboard: " + Linked);
			var (lines, _) = PreviewLog.Since(0);
			Assert.Equal("Dashboard: " + Url, lines.Last());
		}

		[Fact]
		public void OutsideATerminalALinkIsItsText()
		{
			// Tests run with their output redirected.
			Assert.Equal(Url, PreviewLog.Link(Url));
			Assert.Equal("the dashboard", PreviewLog.Link(Url, "the dashboard"));
		}
	}
}
