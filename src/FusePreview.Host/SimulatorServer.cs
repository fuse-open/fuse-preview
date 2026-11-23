using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Outracks;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// Accepts the preview client and speaks the simulator protocol: each message
	// is a type string, a byte count and the payload (BinaryMessage).
	public class SimulatorServer : IDisposable
	{
		readonly TcpListener _listener;
		readonly Action<string> _log;
		bool _running = true;

		public SimulatorServer(int port, Action<string> log)
		{
			_log = log;
			_listener = new TcpListener(IPAddress.Any, port);
			_listener.Start();

			new Thread(AcceptLoop) { IsBackground = true }.Start();
			_log("Simulator host listening on port " + port);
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
				catch (SocketException)
				{
					return;
				}
				catch (InvalidOperationException)
				{
					return;
				}

				new Thread(() => Serve(client)) { IsBackground = true }.Start();
			}
		}

		void Serve(TcpClient client)
		{
			using (client)
			using (var stream = client.GetStream())
			using (var reader = new BinaryReader(stream))
			using (var writer = new BinaryWriter(stream))
			{
				_log("Preview client connected from " + client.Client.RemoteEndPoint);
				BinaryMessage.WriteTo(new DebugLog("host", "host", "connected"), writer);
				writer.Flush();

				try
				{
					while (_running)
					{
						var message = BinaryMessage.ReadFrom(reader);
						_log("client message: " + message.Type);
					}
				}
				catch (EndOfStreamException) { }
				catch (IOException) { }
				catch (ObjectDisposedException) { }

				_log("Preview client disconnected");
			}
		}

		public void Dispose()
		{
			_running = false;
			_listener.Stop();
		}
	}
}
