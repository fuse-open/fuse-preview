using System;
using Uno;
using Uno.Collections;
using System.IO;
using Uno.Net;
using Uno.Net.Sockets;
using Uno.Threading;
using Uno.Diagnostics;

namespace Outracks.Simulator
{
	using Protocol;
	
	public class FailedToConnectToEndPoint : Exception
	{
		public FailedToConnectToEndPoint(IPEndPoint endpoint, Exception e)
			: base(endpoint.ToString() + ": " + e.Message)
		{ }
	}

	public class FailedToConnectToSimulator : Exception
	{
		public FailedToConnectToSimulator(IEnumerable<Exception> innerExceptions)
			: base("Failed to connect to simulator host: " + innerExceptions.ToIndentedLines())
		{
		}
	}

	public static class ToIndentedLinesExtension
	{
		public static string ToIndentedLines(this IEnumerable<Exception> innerExceptions)
		{
			var s = "";
			foreach (var e in innerExceptions)
				s += "    " + e.Message + "\n";
			return s;
		}
	}

	public static class ConnectToFirstRespondingEndpoint
	{
		public static Task<Socket> Execute(IEnumerable<IPEndPoint> simulatorEndpoints)
		{
			var isNotConnected = new AutoResetEvent(true);
			var socketTasks = new List<Task<Socket>>();
			foreach (var endpoint in simulatorEndpoints)
				socketTasks.Add(Tasks.Run<Socket>(new ConnectToEndpointClosure(endpoint, isNotConnected).Execute));

			return Tasks.WaitForFirstResult<Socket>(socketTasks, OnNoResult);
		}

		static Socket OnNoResult(IEnumerable<Exception> exceptions)
		{
			throw new FailedToConnectToSimulator(exceptions);
		}
	}

	class ConnectionAlreadyEstablished : Exception
	{
		public ConnectionAlreadyEstablished()
			: base("Connection already established")
		{
		}
	}

	class ConnectToEndpointClosure
	{
		readonly IPEndPoint _endpoint;
		readonly EventWaitHandle _isNotConnected;

		public ConnectToEndpointClosure(IPEndPoint endpoint, EventWaitHandle isNotConnected)
		{
			_endpoint = endpoint;
			_isNotConnected = isNotConnected;
		}

		public Socket Execute()
		{
			try
			{
				var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
				socket.Connect(_endpoint);

				if (_isNotConnected.WaitOne(0) == false)
				{
					socket.Dispose();
					throw new ConnectionAlreadyEstablished();
				}

				return socket;
			}
			catch (Exception e)
			{
				throw new FailedToConnectToEndPoint(_endpoint, e);
			}
		}
	}

	public class SimulatorClient : IDisposable
	{
		readonly Socket _socket;
		readonly NetworkStream _stream;
		readonly BinaryWriter _writer;
		readonly BinaryReader _reader;
		readonly ConcurrentQueue<IBinaryMessage> _messagesFromClient = new ConcurrentQueue<IBinaryMessage>();
		readonly ConcurrentQueue<IBinaryMessage> _messagesToClient = new ConcurrentQueue<IBinaryMessage>();
		readonly Thread _readWorker;
		readonly Thread _writeWorker;

		public ConcurrentQueue<IBinaryMessage> IncomingMessages 
		{ 
			get { return _messagesToClient; } 
		}

		public void Send(IBinaryMessage message)
		{
			_messagesFromClient.Enqueue(message);
		}

		SimulatorClient(Socket socket)
		{
			_socket = socket;
			_stream = new NetworkStream(_socket);
			_writer = new BinaryWriter(_stream);
			_reader = new BinaryReader(_stream);
			
			_readWorker = new Thread(ReadLoop);
			_writeWorker = new Thread(WriteLoop);

			_readWorker.Start();
			_writeWorker.Start();
		}

		// Uno has no volatile; the loops read this between messages, so they stop soon after.
		bool _running = true;

		void ReadLoop()
		{
			try
			{
				while (_running)
				{
					while (_socket.Poll(0, SelectMode.Read))
						_messagesToClient.Enqueue(BinaryMessage.ReadFrom(_reader));

					Thread.Sleep(10);
				}
			}
			catch(Exception e)
			{
				_messagesToClient.Enqueue(new Error(ExceptionInfo.Capture(e)));
			}
		}

		void WriteLoop()
		{
			try
			{
				while (_running)
				{
					IBinaryMessage message;
					while (_messagesFromClient.TryDequeue(out message))
						message.WriteTo(_writer);

					Thread.Sleep(10);
				}
			}
			catch (Exception e)
			{
				_messagesToClient.Enqueue(new Error(ExceptionInfo.Capture(e)));
				_running = false;
			}
		}

		// Stops both loops and closes the connection; safe to call more than once. The socket is
		// closed before waiting for the loops, so neither stays blocked in a read or a write.
		public void Dispose()
		{
			if (_disposed)
				return;
			_disposed = true;
			_running = false;

			try
			{
				_socket.Shutdown(SocketShutdown.Both);
				_socket.Close();
			}
			catch (Exception e)
			{
				debug_log(e.Message);
			}

			_readWorker.Join();
			_writeWorker.Join();
			_stream.Dispose();
		}

		bool _disposed;

		// The app is connected to one host at a time: a new connection closes the one before
		// (which may have been lost with its threads still running), and the last is closed when
		// the app exits.
		static SimulatorClient _current;
		static bool _closesOnExit;

		public static SimulatorClient Open(Socket socket)
		{
			CloseCurrent();
			if (!_closesOnExit)
			{
				Uno.Platform.CoreApp.Terminating += Closure.ToAppStateChangeHandler(CloseCurrent);
				_closesOnExit = true;
			}
			_current = new SimulatorClient(socket);
			return _current;
		}

		static void CloseCurrent()
		{
			if (_current != null)
				_current.Dispose();
			_current = null;
		}
	}

}
