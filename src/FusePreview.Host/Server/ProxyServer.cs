using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Threading;

namespace Fuse.Preview
{
	// The port the preview apps connect to first. An app says which project it was built from
	// and with which defines, and is told the addresses of the host, which serves the preview.
	// Each app gets one answer, then the connection is closed.
	public sealed class ProxyServer : IDisposable
	{
		public const int DefaultPort = 12124;

		readonly TcpListener _listener;
		readonly PreviewConnection _connection;
		readonly string _projectPath;
		readonly string[] _defines;
		volatile bool _running = true;

		public ProxyServer(PreviewConnection connection, string projectPath, string[] defines)
		{
			_connection = connection;
			_projectPath = projectPath;
			_defines = defines;
			_listener = new TcpListener(connection.ListenAddress, connection.ProxyPort);
			_listener.Start();
			new Thread(AcceptLoop) { IsBackground = true, Name = "Preview proxy" }.Start();
		}

		void AcceptLoop()
		{
			while (_running)
			{
				TcpClient client;
				try
				{
					client = _listener.AcceptTcpClient();
				}
				catch (SocketException) { return; }
				catch (ObjectDisposedException) { return; }
				catch (InvalidOperationException) { return; }

				new Thread(() => Answer(client)) { IsBackground = true }.Start();
			}
		}

		void Answer(TcpClient client)
		{
			using (client)
			{
				try
				{
					client.ReceiveTimeout = 10000;
					var stream = client.GetStream();
					var reader = new BinaryReader(stream);
					var writer = new BinaryWriter(stream);

					var project = reader.ReadString();
					var defines = reader.ReadString().Split(' ', StringSplitOptions.RemoveEmptyEntries);

					// An app built from another project, by a fuse-preview that used this port.
					if (!SameProject(project, _projectPath, PathsIgnoreCase))
					{
						PreviewLog.Debug("An app built from " + project + " connected; this preview is of " + _projectPath);
						writer.Write("DESIGNER_NOT_RUNNING");
						writer.Flush();
						return;
					}

					if (!defines.OrderBy(d => d).SequenceEqual(_defines.OrderBy(d => d)))
						PreviewLog.Info("The app was built with other defines (" + Describe(defines) + ") than this preview ("
							+ Describe(_defines) + "). This is normally OK.");

					var addresses = _connection.AppAddresses().ToArray();
					writer.Write("SUCCESS");
					writer.Write(addresses.Length);
					foreach (var address in addresses)
					{
						writer.Write(address.ToString());
						writer.Write(_connection.HostPort);
					}
					writer.Flush();
				}
				catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException)
				{
					PreviewLog.Debug("Preview app left the proxy: " + e.Message);
				}
			}
		}

		// Windows and macOS file systems ignore case, and on Windows the same folder is often
		// spelled with another case, e.g. 'c:\' in VS Code's terminal and 'C:\' elsewhere.
		static readonly bool PathsIgnoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

		internal static bool SameProject(string a, string b, bool ignoreCase) =>
			string.Equals(a, b, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

		static string Describe(string[] defines) => defines.Length == 0 ? "none" : string.Join(" ", defines);

		public void Dispose()
		{
			_running = false;
			_listener.Stop();
		}
	}
}
