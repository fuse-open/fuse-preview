using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Fuse.Preview
{
	// How preview apps reach this fuse-preview: the ports, which addresses it listens on and
	// tells the apps about, and the token an app has to present. The token is built into the
	// app, so only apps built from this project can fetch it.
	public sealed class PreviewConnection
	{
		public int ProxyPort { get; }
		public int HostPort => ProxyPort + 1;

		// Simulators, emulators and USB-connected Android devices (through adb reverse) reach
		// this machine on loopback. Only devices on Wi-Fi, like iOS devices, need the network.
		public bool Lan { get; }

		public string Token { get; }

		public PreviewConnection(int proxyPort, bool lan, string token)
		{
			ProxyPort = proxyPort;
			Lan = lan;
			Token = token;
		}

		public IPAddress ListenAddress => Lan ? IPAddress.Any : IPAddress.Loopback;

		// The addresses apps try, in order.
		public IEnumerable<IPAddress> AppAddresses() =>
			Lan ? new[] { IPAddress.Loopback }.Union(LanAddresses()) : new[] { IPAddress.Loopback };

		// This machine's addresses on the network, for devices on Wi-Fi.
		public IReadOnlyList<IPAddress> LanAddresses()
		{
			IEnumerable<IPAddress> fromDns;
			try
			{
				fromDns = Dns.GetHostEntry(Dns.GetHostName()).AddressList.Reverse();
			}
			catch (SocketException)
			{
				fromDns = null;
			}
			return ChooseAddresses(fromDns, Interfaces, OperatingSystem.IsWindows());
		}

		// A network interface, as far as choosing addresses goes.
		internal sealed class Interface
		{
			public string Name;
			public bool HasGateway;
			public IReadOnlyList<IPAddress> Addresses;
		}

		// The addresses are built into the app, so a change means a rebuild: the choice has to
		// be stable between runs and reboots.
		//
		// The host name is what macOS resolves to its LAN addresses, so that is used as long as
		// it gives any. On Debian and Ubuntu it resolves to 127.0.1.1 only, and when it does not
		// resolve at all, the interfaces are used instead. On Windows the host name resolves to
		// every adapter, in no set order, including WSL's and Hyper-V's, whose addresses change
		// on every boot, so there only the interfaces with a default gateway are used, which
		// the Wi-Fi and Ethernet adapters have and those virtual adapters do not.
		internal static IReadOnlyList<IPAddress> ChooseAddresses(IEnumerable<IPAddress> fromDns,
			Func<IEnumerable<Interface>> interfaces, bool isWindows)
		{
			if (!isWindows && fromDns != null)
			{
				var resolved = fromDns.Where(IsUsable).Distinct().ToList();
				if (resolved.Count > 0)
					return resolved;
			}

			var usable = interfaces()
				.Select(i => new { i.Name, i.HasGateway, Addresses = i.Addresses.Where(IsUsable).ToList() })
				.Where(i => i.Addresses.Count > 0)
				.ToList();

			if (isWindows && usable.Any(i => i.HasGateway))
				usable = usable.Where(i => i.HasGateway).ToList();

			return usable
				.OrderBy(i => i.HasGateway ? 0 : 1)
				.ThenBy(i => i.Name, StringComparer.Ordinal)
				.SelectMany(i => i.Addresses)
				.Distinct()
				.ToList();
		}

		// IPv4 addresses another machine can reach: not loopback, such as Debian's 127.0.1.1,
		// and not link-local, which an adapter has when it got no address.
		internal static bool IsUsable(IPAddress ip)
		{
			if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip))
				return false;
			var bytes = ip.GetAddressBytes();
			return !(bytes[0] == 169 && bytes[1] == 254);
		}

		static IEnumerable<Interface> Interfaces()
		{
			NetworkInterface[] all;
			try
			{
				all = NetworkInterface.GetAllNetworkInterfaces();
			}
			catch (NetworkInformationException)
			{
				return Enumerable.Empty<Interface>();
			}

			return all
				.Where(i => i.OperationalStatus == OperationalStatus.Up
					&& i.NetworkInterfaceType != NetworkInterfaceType.Loopback
					&& i.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
				.Select(i =>
				{
					var properties = i.GetIPProperties();
					return new Interface
					{
						Name = i.Name,
						HasGateway = HasGateway(properties),
						Addresses = properties.UnicastAddresses.Select(a => a.Address).ToList(),
					};
				})
				.ToList();
		}

		static bool HasGateway(IPInterfaceProperties properties)
		{
			try
			{
				return properties.GatewayAddresses.Any(g =>
					g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
			}
			catch (PlatformNotSupportedException)
			{
				return false;
			}
		}

		public bool IsValidToken(string token) =>
			token != null && CryptographicOperations.FixedTimeEquals(
				Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(Token));

		// Where a project's preview builds go, with the files below.
		public static string PreviewDir(string projectPath) =>
			Path.Combine(Path.GetDirectoryName(projectPath), "build", "preview");

		// The host port of the preview running for a project, as decimal text, for tools such
		// as 'fuse-preview highlight' to find it. Written when the host listens and deleted when
		// it stops; a preview that was killed leaves it behind.
		public static string HostFileFor(string projectPath) => Path.Combine(PreviewDir(projectPath), ".host");

		// One token per project, kept with its preview builds. A new token changes the app's
		// code, so it is kept between runs to spare a rebuild, and so an installed app keeps
		// working when fuse-preview restarts.
		public static string TokenFor(string projectPath)
		{
			var existing = ExistingTokenFor(projectPath);
			if (existing != null)
				return existing;

			var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
			Directory.CreateDirectory(PreviewDir(projectPath));
			File.WriteAllText(TokenFile(projectPath), token);
			return token;
		}

		// The project's token, or null if no preview has made one yet.
		public static string ExistingTokenFor(string projectPath)
		{
			try
			{
				var existing = File.ReadAllText(TokenFile(projectPath)).Trim();
				if (existing.Length >= 32 && existing.All(Uri.IsHexDigit))
					return existing;
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
			return null;
		}

		static string TokenFile(string projectPath) => Path.Combine(PreviewDir(projectPath), ".token");
	}
}
