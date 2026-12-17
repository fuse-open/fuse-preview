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

		static PreviewConnection.Interface Interface(string name, bool gateway, params string[] addresses) =>
			new PreviewConnection.Interface { Name = name, HasGateway = gateway, Addresses = addresses.Select(IPAddress.Parse).ToList() };

		static IPAddress[] Ips(params string[] addresses) => addresses.Select(IPAddress.Parse).ToArray();

		static string[] Strings(IEnumerable<IPAddress> addresses) => addresses.Select(a => a.ToString()).ToArray();

		[Fact]
		public void ResolvedAddressesAreUsedOffWindows()
		{
			var chosen = PreviewConnection.ChooseAddresses(Ips("fe80::1", "192.168.1.5", "127.0.0.1", "192.168.1.5"),
				() => throw new InvalidOperationException("the interfaces are not needed"), isWindows: false);
			Assert.Equal(new[] { "192.168.1.5" }, Strings(chosen));
		}

		[Fact]
		public void DebianLoopbackHostNameFallsBackToTheInterfaces()
		{
			var interfaces = new[]
			{
				Interface("lo", false, "127.0.0.1"),
				Interface("docker0", false, "172.17.0.1"),
				Interface("wlp2s0", true, "192.168.1.10", "fe80::abcd"),
			};
			var chosen = PreviewConnection.ChooseAddresses(Ips("127.0.1.1"), () => interfaces, isWindows: false);
			Assert.Equal(new[] { "192.168.1.10", "172.17.0.1" }, Strings(chosen));
		}

		[Fact]
		public void UnresolvedHostNameFallsBackToTheInterfaces()
		{
			var chosen = PreviewConnection.ChooseAddresses(null, () => new[] { Interface("en0", false, "10.0.0.2") }, isWindows: false);
			Assert.Equal(new[] { "10.0.0.2" }, Strings(chosen));
		}

		[Fact]
		public void OnWindowsOnlyAdaptersWithAGatewayAreUsedInAStableOrder()
		{
			var interfaces = new[]
			{
				Interface("vEthernet (WSL)", false, "172.20.1.1"),
				Interface("Wi-Fi", true, "192.168.1.20"),
				Interface("VirtualBox Host-Only Network", false, "192.168.56.1"),
				Interface("Ethernet", true, "10.0.0.5", "169.254.3.4"),
			};
			var expected = new[] { "10.0.0.5", "192.168.1.20" };

			Assert.Equal(expected, Strings(PreviewConnection.ChooseAddresses(Ips("172.20.1.1", "192.168.1.20"), () => interfaces, isWindows: true)));
			Assert.Equal(expected, Strings(PreviewConnection.ChooseAddresses(null, () => interfaces.AsEnumerable().Reverse(), isWindows: true)));
		}

		[Fact]
		public void OnWindowsWithoutAGatewayEveryAdapterIsUsed()
		{
			var interfaces = new[]
			{
				Interface("Wi-Fi", false, "192.168.137.1"),
				Interface("Ethernet", false, "169.254.1.1", "10.1.1.1"),
			};
			Assert.Equal(new[] { "10.1.1.1", "192.168.137.1" }, Strings(PreviewConnection.ChooseAddresses(null, () => interfaces, isWindows: true)));
		}

		[Fact]
		public void OnlyAddressesOtherMachinesCanReachAreUsable()
		{
			Assert.True(PreviewConnection.IsUsable(IPAddress.Parse("192.168.0.2")));
			Assert.False(PreviewConnection.IsUsable(IPAddress.Parse("127.0.1.1")));
			Assert.False(PreviewConnection.IsUsable(IPAddress.Parse("169.254.10.20")));
			Assert.False(PreviewConnection.IsUsable(IPAddress.Parse("fe80::1")));
		}

		[Fact]
		public void FirewallHints()
		{
			Assert.Contains("Windows Defender Firewall", PreviewRunner.FirewallHint(12124, isWindows: true, isLinux: false));
			Assert.Contains("ufw allow 12124:12125/tcp", PreviewRunner.FirewallHint(12124, isWindows: false, isLinux: true));
			Assert.Contains("--add-port=12124-12125/tcp", PreviewRunner.FirewallHint(12124, isWindows: false, isLinux: true));
			Assert.Null(PreviewRunner.FirewallHint(12124, isWindows: false, isLinux: false));
		}

		[Theory]
		[InlineData("/Users/me/App/App.unoproj", "\"/Users/me/App/App.unoproj\"")]
		[InlineData(@"C:\Users\me\App.unoproj", @"""C:\\Users\\me\\App.unoproj""")]
		[InlineData("/tmp/say \"hi\"/App.unoproj", @"""/tmp/say \""hi\""/App.unoproj""")]
		[InlineData("a\nb\rc\td", @"""a\nb\rc\td""")]
		[InlineData("bell\u0007", @"""bell\u0007""")]
		[InlineData("Café", "\"Café\"")]
		[InlineData("", "\"\"")]
		public void StringsInTheAppClassAreUnoLiterals(string value, string literal)
		{
			Assert.Equal(literal, ApplicationClassGenerator.Literal(value));
		}

		[Fact]
		public void ApplicationClassConfiguresDotNetReflection()
		{
			var connection = new PreviewConnection(12124, lan: false, token: "tok");
			var code = ApplicationClassGenerator.CreateApplicationClass(
				"DemoApp.unoproj",
				new[] { "Designer" },
				"DemoApp",
				Outracks.Simulator.Bytecode.TypeName.Parse("Outracks.Simulator.GeneratedApplication"),
				connection);
			Assert.Contains("if defined(CPLUSPLUS)", code);
			Assert.Contains("else if defined(DOTNET)", code);
			Assert.Contains("Reflection = new DotNetReflection();", code);
		}

		[Fact]
		public void HelloRoundTrip()
		{
			using (var stream = new MemoryStream())
			{
				using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
					new Hello(Hello.CurrentProtocol, "secret", Hello.AppRole).WriteTo(writer);

				stream.Position = 0;
				using (var reader = new BinaryReader(stream))
				{
					var hello = BinaryMessage.ReadFrom(reader, maxLength: 4096).TryParse(Hello.MessageType, Hello.ReadDataFrom);
					Assert.Equal(Hello.CurrentProtocol, hello.Value.Protocol);
					Assert.Equal("secret", hello.Value.Token);
					Assert.Equal(Hello.AppRole, hello.Value.Role);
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
