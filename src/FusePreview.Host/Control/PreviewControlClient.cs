using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Outracks;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// What the preview said about a command: whether it was done, and a line for the user.
	public sealed class PreviewControlReply
	{
		public bool Succeeded { get; }
		public string Message { get; }

		public PreviewControlReply(bool succeeded, string message)
		{
			Succeeded = succeeded;
			Message = message;
		}
	}

	// The preview could not be reached, or stopped answering. The message is for the user.
	public sealed class PreviewControlException : Exception
	{
		public PreviewControlException(string message) : base(message) { }
	}

	// Controls the preview running for a project from another process on this machine, such
	// as 'fuse-preview highlight' or an editor's language server. It finds the host through the
	// files the preview keeps in build/preview (the host port and the token), says hello with
	// the control role, waits for the host to accept it, and then sends commands, each answered
	// by the host. The connection stays open for as many commands as the caller sends, until it
	// is disposed.
	//
	// Commands are synchronous and run one at a time. Dispose may be called from another thread
	// and cancels a command in flight. A language server should send from one worker that keeps
	// only the latest cursor position, and on PreviewControlException connect again (which reads
	// build/preview/.host again) and resend.
	public sealed class PreviewControlClient : IDisposable
	{
		static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

		// Answers from the app, e.g. a large element tree, can be several megabytes.
		const int MaxMessageLength = 16 * 1024 * 1024;

		readonly TcpClient _client;
		readonly BinaryReader _reader;
		readonly BinaryWriter _writer;
		readonly object _lock = new object();
		volatile bool _connected = true;
		volatile bool _disposed;

		public string ProjectPath { get; }

		PreviewControlClient(string projectPath, TcpClient client)
		{
			ProjectPath = projectPath;
			_client = client;
			var stream = client.GetStream();
			_reader = new BinaryReader(stream);
			_writer = new BinaryWriter(stream);
		}

		// False once a command found the connection closed or unanswered, or after Dispose;
		// connect again to go on, e.g. after the preview was restarted.
		public bool IsConnected => _connected;

		// Connects to the preview of the project (a .unoproj path). Throws PreviewControlException
		// when no preview is running for it, it refuses the connection, or it does not answer
		// within the timeout, which also applies to each command.
		public static PreviewControlClient Connect(string projectPath, TimeSpan? timeout = null)
		{
			var wait = timeout ?? DefaultTimeout;
			var port = HostPort(projectPath);
			var token = PreviewConnection.ExistingTokenFor(projectPath);
			if (port == null || token == null)
				throw NotRunning(projectPath);

			var client = new TcpClient(AddressFamily.InterNetwork);
			try
			{
				// Not with ConnectAsync: its end is reported on the thread pool, which can be busy for longer than we wait.
				Exception failure = null;
				var connecting = new Thread(() =>
				{
					try { client.Connect(IPAddress.Loopback, port.Value); }
					catch (Exception e) { failure = e; }
				}) { IsBackground = true, Name = "Connect to preview" };
				connecting.Start();
				if (!connecting.Join(wait))
					throw new PreviewControlException("The preview of " + projectPath + " (port " + port + ") did not answer.");
				// Refused: the preview was stopped without removing its file, e.g. killed.
				if (failure is SocketException)
					throw NotRunning(projectPath);
				if (failure != null)
					throw failure;

				client.ReceiveTimeout = (int)wait.TotalMilliseconds;
				client.SendTimeout = (int)wait.TotalMilliseconds;

				var control = new PreviewControlClient(projectPath, client);
				control.Write(new Hello(Hello.CurrentProtocol, token, Hello.ControlRole));

				// Nothing more is sent before the host has answered, so a refusal always arrives.
				var answer = control.ReadAnswer(out _);
				if (!answer.Succeeded)
					throw new PreviewControlException(answer.Message);
				return control;
			}
			catch (Exception e) when (IsTimeout(e) || e is InvalidDataException)
			{
				client.Dispose();
				throw new PreviewControlException("No preview of " + projectPath + " is answering on port " + port
					+ "; build/preview/.host may be left over from a preview that stopped.");
			}
			catch (Exception e) when (e is IOException || e is ObjectDisposedException)
			{
				client.Dispose();
				throw new PreviewControlException("The preview of " + projectPath + " (port " + port + ") closed the connection.");
			}
			catch
			{
				client.Dispose();
				throw;
			}
		}

		// The port in the project's .host file, or null if there is none.
		static int? HostPort(string projectPath)
		{
			string text;
			try
			{
				text = File.ReadAllText(PreviewConnection.HostFileFor(projectPath)).Trim();
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				return null;
			}
			return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var port) && port > 0 && port <= 65535
				? port
				: (int?)null;
		}

		// A preview started with another --port while this one runs is not found this way; the
		// .host file names the one started last.
		static PreviewControlException NotRunning(string projectPath) =>
			new PreviewControlException("No preview is running for " + projectPath + "; start one with 'fuse-preview <target>' first.");

		// Asks the apps to outline the elements made from a line of a UX file of the project.
		public PreviewControlReply Highlight(string file, int line) =>
			Send(new Highlight(Path.GetFullPath(file), line));

		public PreviewControlReply ClearHighlight() => Send(new Highlight("", 0));

		public PreviewControlReply SetDesignMode(bool on) =>
			Send(new PreviewCommand(on ? PreviewCommand.DesignOn : PreviewCommand.DesignOff));

		// Asks the app (the one that connected first) about itself, for debugging: kind and
		// argument as AppQuery has them. The host waits up to 15 seconds for the app, so this does.
		public PreviewControlReply Ask(string kind, string argument)
		{
			var timeout = _client.ReceiveTimeout;
			_client.ReceiveTimeout = (int)TimeSpan.FromSeconds(20).TotalMilliseconds;
			try
			{
				return Send(new AppQuery(0, kind, argument));
			}
			finally
			{
				if (_connected)
					_client.ReceiveTimeout = timeout;
			}
		}

		// Has the host send this connection the project's problems (ProjectIssues) and the
		// elements tapped in design mode (SourceShown), read with ReadEvent. The connection then
		// takes no more commands, and waits for events as long as they take to come.
		public void Subscribe()
		{
			var answer = Send(new PreviewCommand(PreviewCommand.Subscribe));
			if (!answer.Succeeded)
				throw new PreviewControlException(answer.Message);
			_client.ReceiveTimeout = 0;
		}

		// The next event after Subscribe. Throws PreviewControlException when the preview stops.
		public IBinaryMessage ReadEvent()
		{
			try
			{
				return BinaryMessage.ReadFrom(_reader, maxLength: MaxMessageLength);
			}
			catch (Exception e) when (e is IOException || e is InvalidDataException || e is ObjectDisposedException)
			{
				Close();
				throw new PreviewControlException("The preview of " + ProjectPath + " closed the connection; it may have stopped.");
			}
		}

		// Sends a message and waits for the host's answer. Throws PreviewControlException when
		// the preview has gone or does not answer in time.
		public PreviewControlReply Send(IBinaryMessage message)
		{
			lock (_lock)
			{
				if (_disposed)
					throw new ObjectDisposedException(nameof(PreviewControlClient));
				if (!_connected)
					throw new PreviewControlException("The connection to the preview is closed.");

				try
				{
					Write(message);
					var answer = ReadAnswer(out var refused);
					// Only a host that refuses the connection after accepting it would send this.
					if (refused)
						Close();
					return answer;
				}
				catch (Exception e) when (e is IOException || e is InvalidDataException || e is ObjectDisposedException)
				{
					Close();
					if (_disposed)
						throw new ObjectDisposedException(nameof(PreviewControlClient));
					throw new PreviewControlException(IsTimeout(e)
						? "The preview of " + ProjectPath + " did not answer in time."
						: "The preview of " + ProjectPath + " closed the connection; it may have stopped.");
				}
			}
		}

		// The host's next DebugLog (done) or Error (not done); refused when the Error says the
		// host refuses the connection.
		PreviewControlReply ReadAnswer(out bool refused)
		{
			refused = false;
			while (true)
			{
				var reply = BinaryMessage.ReadFrom(_reader, maxLength: MaxMessageLength);

				var log = reply.TryParse(DebugLog.MessageType, DebugLog.ReadDataFrom);
				if (log.HasValue)
					return new PreviewControlReply(true, log.Value.Message);

				var error = reply.TryParse(Error.MessageType, Error.ReadDataFrom);
				if (error.HasValue)
				{
					refused = error.Value.Exception.Type.FullName == Hello.RefusedType;
					return new PreviewControlReply(false, error.Value.Exception.Message);
				}

				// Anything else is not an answer, e.g. from a newer host; wait for one.
			}
		}

		static bool IsTimeout(Exception e)
		{
			var code = (e.InnerException as SocketException)?.SocketErrorCode;
			return code == SocketError.TimedOut || code == SocketError.WouldBlock;
		}

		void Write(IBinaryMessage message)
		{
			message.WriteTo(_writer);
			_writer.Flush();
		}

		void Close()
		{
			_connected = false;
			_client.Dispose();
		}

		// Not under the lock: closing the socket is what ends a command waiting for its answer.
		public void Dispose()
		{
			_disposed = true;
			Close();
		}
	}
}
