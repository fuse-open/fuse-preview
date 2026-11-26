using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Outracks.IPC;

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
			Lan ? NetworkHelper.GetInterNetworkIps() : new[] { IPAddress.Loopback };

		public bool IsValidToken(string token) =>
			token != null && CryptographicOperations.FixedTimeEquals(
				Encoding.UTF8.GetBytes(token), Encoding.UTF8.GetBytes(Token));

		// One token per project, kept with its preview builds. A new token changes the app's
		// code, so it is kept between runs to spare a rebuild, and so an installed app keeps
		// working when fuse-preview restarts.
		public static string TokenFor(string projectPath)
		{
			var dir = Path.Combine(Path.GetDirectoryName(projectPath), "build", "preview");
			var file = Path.Combine(dir, ".token");

			try
			{
				var existing = File.ReadAllText(file).Trim();
				if (existing.Length >= 32 && existing.All(Uri.IsHexDigit))
					return existing;
			}
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }

			var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
			Directory.CreateDirectory(dir);
			File.WriteAllText(file, token);
			return token;
		}
	}
}
