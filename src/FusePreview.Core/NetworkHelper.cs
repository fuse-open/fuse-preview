using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reactive;
using System.Text;
using System.Text.RegularExpressions;
using Outracks.Diagnostics;

namespace Outracks.IPC
{
	public class NetworkHelper
	{

		/// <exception cref="UnableToResolveHostNameException"></exception>
		public static IEnumerable<IPAddress> GetInterNetworkIps()
		{
			try
			{
				var hostNameOrAddress = Dns.GetHostName();
				return GetIP(hostNameOrAddress);
			}
			catch (Exception e)
			{
				if (Platform.IsMac)
					return GetIPFallbackSafe();
				else
					throw new UnableToResolveHostNameException(e);
			}
		}

		static IEnumerable<IPAddress> GetIP(string hostNameOrAddress)
		{
			var addressList = Dns.GetHostEntry(hostNameOrAddress).AddressList;
			return
				new[] { IPAddress.Loopback }
					.Union(
						addressList
							.Where(ip => ip.AddressFamily == AddressFamily.InterNetwork)
							.Reverse());
		}

		static IEnumerable<IPAddress> GetIPFallbackSafe()
		{
			try
			{
				return GetIpFallback();
			}
			catch (Exception e)
			{
				throw new UnableToResolveHostNameException(e);
			}
		}

		static IEnumerable<IPAddress> GetIpFallback()
		{
			var ifConfigInfo = new ProcessStartInfo()
			{
				FileName = "ifconfig",
				UseShellExecute = false,
				RedirectStandardOutput = true,
				RedirectStandardError = true
			};

			var ifConfig = Process.Start(ifConfigInfo);
			var output = new StringBuilder();
			var errors = new StringBuilder();

			ifConfig.ConsumeOutAndErr(
				Observer.Create<string>(str => output.Append(str)),
				Observer.Create<string>(str => errors.Append(str)))
				.Wait();

			if (errors.Length > 0)
				throw new IfConfigErrorException(errors.ToString());

			return ExtractIpsFromIfconfigOutput(output.ToString());
		}

		internal static IEnumerable<IPAddress> ExtractIpsFromIfconfigOutput(string ifconfigOutput)
		{
			return Regex.Matches(ifconfigOutput, @"inet\s+(?<ip>\d+\.\d+\.\d+\.\d+)")
				.Cast<Match>()
				.Select(matchResult => IPAddress.Parse(matchResult.Groups["ip"].Value));
		}
	}

	class IfConfigErrorException : Exception
	{
		public IfConfigErrorException(string message)
			: base(message)
		{
		}
	}

	public class UnableToResolveHostNameException : AggregateException
	{
		public UnableToResolveHostNameException()
			: base("Unable to resolve host name.")
		{
		}

		public UnableToResolveHostNameException(Exception innerExceptions)
			: base("Unable to resolve host name.", innerExceptions)
		{
		}
	}
}