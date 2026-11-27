using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// The first message an app sends the host. The host only talks to apps that speak its
	// protocol and know the token it built into them, so other programs on the network
	// cannot fetch the project. Keep the protocol and token first, so any two versions can
	// tell that they do not match. Tools on this machine that control the preview, e.g.
	// 'fuse-preview highlight', say hello too, with the token from build/preview/.token
	// and the control role: they get no UX, and what they send goes to the apps.
	public sealed class Hello : IBinaryMessage
	{
		public static readonly string MessageType = "Hello";

		// Raise this when a change to the messages means an app and a host built by
		// different versions of fuse-preview no longer understand each other.
		public const int CurrentProtocol = 3;

		// The host answers an app it will not talk to with an Error of this type, which every
		// version of the app can read.
		public const string RefusedType = "Outracks.Simulator.PreviewRefused";

		public const string AppRole = "app";
		public const string ControlRole = "control";

		public string Type { get { return MessageType; } }

		public int Protocol { get; private set; }
		public string Token { get; private set; }
		public string Role { get; private set; }

		public Hello(int protocol, string token, string role)
		{
			Protocol = protocol;
			Token = token;
			Role = role;
		}

		Hello() {}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(Protocol);
			writer.Write(Token ?? "");
			writer.Write(Role ?? AppRole);
		}

		public static Hello ReadDataFrom(BinaryReader reader)
		{
			var protocol = reader.ReadInt32();
			var token = reader.ReadString();
			// Older versions end here; they are refused for their protocol anyway.
			var role = protocol >= 3 ? reader.ReadString() : AppRole;
			return new Hello(protocol, token, role);
		}
	}
}
