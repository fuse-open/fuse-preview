using Uno;
using Uno.IO;
using Uno.Net;
using Uno.Collections;

namespace Outracks.Simulator.Client
{
	// Where the app last found fuse-preview by a scanned QR code or a typed IP, tried with the
	// addresses built into the app, so it finds the computer again after the computer's address
	// changed, e.g. on another Wi-Fi network.
	static class RememberedComputer
	{
		static string FilePath
		{
			get { return Path.Combine(Directory.GetUserDirectory(UserDirectory.Data), "fuse-preview-computer.txt"); }
		}

		// The remembered addresses first, then the built-in ones.
		public static IPEndPoint[] With(IPEndPoint[] builtIn)
		{
			var all = new List<IPEndPoint>();
			foreach (var endpoint in Load())
				Add(all, endpoint);
			foreach (var endpoint in builtIn)
				Add(all, endpoint);
			return all.ToArray();
		}

		public static void Remember(IPEndPoint[] endpoints)
		{
			var text = "";
			foreach (var endpoint in endpoints)
				text += endpoint.Address.ToString() + " " + endpoint.Port + "\n";
			try
			{
				File.WriteAllText(FilePath, text);
			}
			catch (Exception e)
			{
				Uno.Diagnostics.Log.Debug("Could not remember the computer's address: " + e.Message);
			}
		}

		static List<IPEndPoint> Load()
		{
			var endpoints = new List<IPEndPoint>();
			try
			{
				if (!File.Exists(FilePath))
					return endpoints;
				foreach (var line in File.ReadAllText(FilePath).Split('\n'))
				{
					var parts = line.Trim().Split(' ');
					if (parts.Length == 2)
						endpoints.Add(new IPEndPoint(IPAddress.Parse(parts[0]), int.Parse(parts[1])));
				}
			}
			catch (Exception e)
			{
				Uno.Diagnostics.Log.Debug("Could not read the remembered address: " + e.Message);
			}
			return endpoints;
		}

		static void Add(List<IPEndPoint> list, IPEndPoint endpoint)
		{
			foreach (var known in list)
				if (known.Port == endpoint.Port && known.Address.ToString() == endpoint.Address.ToString())
					return;
			list.Add(endpoint);
		}
	}
}
