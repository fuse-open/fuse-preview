using System.Linq;
using Fuse.Preview;
using FusePreview.Cli;
using Outracks.Simulator.Protocol;
using Xunit;

namespace FusePreview.Tests
{
	// The QR code of 'fuse-preview --qr': what it holds, how apps read it, and the option.
	public class PreviewLinkTests
	{
		[Fact]
		public void ALinkHoldsTheProjectPortAndAddresses()
		{
			var link = new PreviewLink("MyApp", 12124, new[] { "192.168.1.5", "10.0.0.3" }).ToString();
			Assert.Equal("fuse-preview://connect?project=MyApp&port=12124&host=192.168.1.5&host=10.0.0.3", link);

			var read = PreviewLink.Parse(link);
			Assert.Equal("MyApp", read.Project);
			Assert.Equal(12124, read.Port);
			Assert.Equal(new[] { "192.168.1.5", "10.0.0.3" }, read.Hosts);
		}

		[Theory]
		[InlineData("https://example.com")]
		[InlineData("fuse-preview://connect?project=A&host=1.2.3.4")]
		[InlineData("fuse-preview://connect?project=A&port=99999&host=1.2.3.4")]
		[InlineData("fuse-preview://connect?project=A&port=12124")]
		[InlineData(null)]
		public void OtherTextIsNotALink(string text)
		{
			Assert.Null(PreviewLink.Parse(text));
		}

		[Fact]
		public void ProjectNamesAreTheFileNameWithOnlyPlainCharacters()
		{
			Assert.Equal("MaterialTransition", PreviewLink.ProjectName("/Users/me/Apps/MaterialTransition.unoproj"));
			Assert.Equal("My_App", PreviewLink.ProjectName(@"C:\Apps\My App.unoproj"));
			// Apps and the host name a project the same way, so a link's project matches.
			Assert.Equal(PreviewLink.ProjectName("/a/My App.unoproj"), PreviewLink.Parse(new PreviewLink("My App", 1, new[] { "1.2.3.4" }).ToString()).Project);
		}

		[Fact]
		public void TheQrCodeIsSquareAndColoredOnlyInATerminal()
		{
			var link = new PreviewLink("MyApp", 12124, new[] { "192.168.1.5" }).ToString();
			var plain = QrCode.Draw(link, colors: false).Split('\n').Where(l => l.Length > 0).ToList();
			Assert.All(plain, l => Assert.Equal(plain[0].TrimEnd('\r').Length, l.TrimEnd('\r').Length));
			// Two rows of modules to a line.
			Assert.InRange(plain.Count, plain[0].TrimEnd('\r').Length / 2, plain[0].TrimEnd('\r').Length / 2 + 1);
			Assert.DoesNotContain('\u001b', string.Join("", plain));
			Assert.Contains("\u001b[30;47m", QrCode.Draw(link, colors: true));
		}

		[Fact]
		public void AnInvertedCodeSwapsLightAndDark()
		{
			var link = new PreviewLink("MyApp", 12124, new[] { "192.168.1.5" }).ToString();
			string Swap(string s) => new string(s.Select(c => c == '█' ? ' ' : c == ' ' ? '█' : c == '▀' ? '▄' : c == '▄' ? '▀' : c).ToArray());

			// Drawn the same way, every module is the other color.
			Assert.Equal(Swap(QrCode.Draw(link, colors: false)), QrCode.Draw(link, colors: false, invert: true));
			Assert.Contains("\u001b[97;40m", QrCode.Draw(link, colors: true, invert: true));
			// With colors, the colors are swapped, not the characters.
			Assert.Equal(QrCode.Draw(link, colors: true).Replace("\u001b[30;47m", ""),
				QrCode.Draw(link, colors: true, invert: true).Replace("\u001b[97;40m", ""));
		}

		[Fact]
		public void QrInvertMeansQr()
		{
			var options = Options.Parse(new[] { "android", "--qr-invert" }, isMacOS: true);
			Assert.True(options.Qr && options.QrInvert && options.Lan && !options.Launch);
		}

		[Fact]
		public void QrMeansOnlyHostingOnTheNetwork()
		{
			var options = Options.Parse(new[] { "android", "--qr" }, isMacOS: true);
			Assert.True(options.Qr);
			Assert.True(options.Lan);
			Assert.False(options.Launch);
			Assert.False(options.Rebuild);
		}
	}
}
