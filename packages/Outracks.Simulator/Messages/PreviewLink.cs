using System;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// What the QR code of 'fuse-preview --qr' holds, for a preview app to scan to find the
	// computer running the preview, e.g.
	// fuse-preview://connect?project=MyApp&port=12124&host=192.168.1.5&host=10.0.0.3
	// The project is the .unoproj's name, so an app can tell a code that is for another project.
	// Shared by the host, which makes it, and the apps, which read it, so it is plain C#/Uno.
	public sealed class PreviewLink
	{
		public const string Prefix = "fuse-preview://connect?";

		public string Project { get; private set; }
		public int Port { get; private set; }
		public string[] Hosts { get; private set; }

		public PreviewLink(string project, int port, string[] hosts)
		{
			Project = Escape(project);
			Port = port;
			Hosts = hosts;
		}

		public override string ToString()
		{
			var text = Prefix + "project=" + Project + "&port=" + Port;
			foreach (var host in Hosts)
				text += "&host=" + host;
			return text;
		}

		// Null when the text is not such a link, or it has no port or host.
		public static PreviewLink Parse(string text)
		{
			if (text == null || !text.Trim().StartsWith(Prefix))
				return null;

			var parts = text.Trim().Substring(Prefix.Length).Split('&');
			var project = "";
			var port = 0;
			var hosts = new string[parts.Length];
			var hostCount = 0;
			foreach (var part in parts)
			{
				var equals = part.IndexOf('=');
				if (equals <= 0)
					continue;
				var key = part.Substring(0, equals);
				var value = part.Substring(equals + 1);
				if (key == "project")
					project = value;
				else if (key == "port")
					port = ParsePort(value);
				else if (key == "host" && value.Length > 0)
					hosts[hostCount++] = value;
			}

			if (port == 0 || hostCount == 0)
				return null;

			var found = new string[hostCount];
			for (var i = 0; i < hostCount; ++i)
				found[i] = hosts[i];
			return new PreviewLink(project, port, found);
		}

		// The name a link gives the project of a .unoproj path.
		public static string ProjectName(string projectPath)
		{
			var name = projectPath ?? "";
			var slash = name.LastIndexOf('/');
			if (name.LastIndexOf('\\') > slash)
				slash = name.LastIndexOf('\\');
			if (slash >= 0)
				name = name.Substring(slash + 1);
			var dot = name.LastIndexOf('.');
			if (dot > 0)
				name = name.Substring(0, dot);
			return Escape(name);
		}

		// Letters, digits, '.', '-' and '_' are kept; anything else would need escaping in a link.
		static string Escape(string name)
		{
			var text = "";
			foreach (var c in name ?? "")
				text += (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_'
					? c.ToString()
					: "_";
			return text;
		}

		// 0 when it is not a port.
		static int ParsePort(string text)
		{
			if (text.Length == 0 || text.Length > 5)
				return 0;
			var port = 0;
			foreach (var c in text)
			{
				if (c < '0' || c > '9')
					return 0;
				port = port * 10 + ((int)c - (int)'0');
			}
			return port <= 65535 ? port : 0;
		}
	}
}
