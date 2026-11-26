using System;
using System.IO;
using System.Linq;
using System.Net;
using Fuse.Preview;
using Outracks;
using Outracks.Simulator.Protocol;
using Xunit;

namespace FusePreview.Tests
{
	public class ConnectionTests : IDisposable
	{
		readonly string _dir = TempDir.Create();

		public void Dispose() => Directory.Delete(_dir, true);

		string Project => Path.Combine(_dir, "App.unoproj");

		[Fact]
		public void TokenIsKeptBetweenRuns()
		{
			var first = PreviewConnection.TokenFor(Project);
			Assert.Equal(32, first.Length);
			Assert.Equal(first, PreviewConnection.TokenFor(Project));
			Assert.True(File.Exists(Path.Combine(_dir, "build", "preview", ".token")));
		}

		[Fact]
		public void BrokenTokenFileIsReplaced()
		{
			Directory.CreateDirectory(Path.Combine(_dir, "build", "preview"));
			File.WriteAllText(Path.Combine(_dir, "build", "preview", ".token"), "nope");
			var token = PreviewConnection.TokenFor(Project);
			Assert.NotEqual("nope", token);
			Assert.Equal(token, PreviewConnection.TokenFor(Project));
		}

		[Fact]
		public void OnlyTheTokenIsAccepted()
		{
			var connection = new PreviewConnection(12124, false, "0123456789abcdef0123456789abcdef");
			Assert.True(connection.IsValidToken("0123456789abcdef0123456789abcdef"));
			Assert.False(connection.IsValidToken("0123456789abcdef0123456789abcdee"));
			Assert.False(connection.IsValidToken(""));
			Assert.False(connection.IsValidToken(null));
		}

		[Fact]
		public void LoopbackUnlessLan()
		{
			var local = new PreviewConnection(12124, false, "t");
			Assert.Equal(IPAddress.Loopback, local.ListenAddress);
			Assert.Equal(new[] { IPAddress.Loopback }, local.AppAddresses().ToArray());
			Assert.Equal(12125, local.HostPort);

			Assert.Equal(IPAddress.Any, new PreviewConnection(12124, true, "t").ListenAddress);
		}

		[Fact]
		public void OnlyIosDevicesNeedTheNetwork()
		{
			Assert.True(PreviewRunner.NeedsLan(new[] { "android", "ios" }));
			Assert.False(PreviewRunner.NeedsLan(new[] { "android", "android-emu", "ios-sim" }));
		}

		[Fact]
		public void HelloRoundTrip()
		{
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
					new Hello(Hello.CurrentProtocol, "secret").WriteTo(writer);

				stream.Position = 0;
				using (var reader = new BinaryReader(stream))
				{
					var hello = BinaryMessage.ReadFrom(reader, maxLength: 4096).TryParse(Hello.MessageType, Hello.ReadDataFrom);
					Assert.Equal(Hello.CurrentProtocol, hello.Value.Protocol);
					Assert.Equal("secret", hello.Value.Token);
				}
			}
		}

		[Fact]
		public void HugeMessageTypesAreRefusedBeforeReadingThem()
		{
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
					writer.Write7BitEncodedInt(int.MaxValue);

				stream.Position = 0;
				using (var reader = new BinaryReader(stream))
					Assert.Throws<InvalidDataException>(() => BinaryMessage.ReadFrom(reader, maxLength: 4096));
			}
		}

		[Fact]
		public void HugeMessagesAreRefusedBeforeReadingThem()
		{
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				{
					writer.Write("Hello");
					writer.Write(int.MaxValue);
				}

				stream.Position = 0;
				using (var reader = new BinaryReader(stream))
					Assert.Throws<InvalidDataException>(() => BinaryMessage.ReadFrom(reader, maxLength: 4096));
			}
		}
	}
}
