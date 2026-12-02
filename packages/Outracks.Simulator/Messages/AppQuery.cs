using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// A question about the running app, for debugging: its element tree (Tree), one element
	// (Inspect), the result of some JavaScript (JavaScript) or a change to an element (Set). A
	// control tool sends it to the host, which passes it to the app that connected first, with an
	// Id of its own; the app answers with an AppAnswer of that Id. Apps that do not know a kind
	// answer that they cannot.
	public sealed class AppQuery : IBinaryMessage
	{
		public static readonly string MessageType = "AppQuery";

		// Argument: "all" to include nodes that are not drawn (triggers, behaviors...).
		public const string Tree = "tree";
		// Argument: a path from the tree ("0/2/1"), or a UX file and line ("MainView.ux:12").
		public const string Inspect = "inspect";
		// Argument: the code.
		public const string JavaScript = "js";
		// How smoothly the app runs, measured over two seconds, and how many elements it has.
		public const string Stats = "stats";
		// Argument: an element's path, a property's name and its new value, one per line. The
		// answer is the element as Inspect describes it.
		public const string Set = "set";
		// Argument: an element's path, and the UX file and line it was made from, a line each.
		// Outlines that element alone in design mode, as the dashboard's tree or a tap selects
		// one, where a Highlight outlines all a UX line made; nothing while the element at the
		// path is not from that line (the app is loading, or its tree changed).
		public const string Outline = "outline";

		public string Type { get { return MessageType; } }

		public int Id { get; private set; }
		public string Kind { get; private set; }
		public string Argument { get; private set; }

		public AppQuery(int id, string kind, string argument)
		{
			Id = id;
			Kind = kind;
			Argument = argument;
		}

		public AppQuery WithId(int id)
		{
			return new AppQuery(id, Kind, Argument);
		}

		public AppQuery WithArgument(string argument)
		{
			return new AppQuery(Id, Kind, argument);
		}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(Id);
			writer.Write(Kind ?? "");
			writer.Write(Argument ?? "");
		}

		public static AppQuery ReadDataFrom(BinaryReader reader)
		{
			var id = reader.ReadInt32();
			var kind = reader.ReadString();
			var argument = reader.ReadString();
			return new AppQuery(id, kind, argument);
		}
	}

	// An app's answer to the AppQuery with the same Id: JSON for Tree and Inspect, the result
	// as text for JavaScript, or, when it did not succeed, why.
	public sealed class AppAnswer : IBinaryMessage
	{
		public static readonly string MessageType = "AppAnswer";

		public string Type { get { return MessageType; } }

		public int Id { get; private set; }
		public bool Succeeded { get; private set; }
		public string Text { get; private set; }

		public AppAnswer(int id, bool succeeded, string text)
		{
			Id = id;
			Succeeded = succeeded;
			Text = text;
		}

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(Id);
			writer.Write(Succeeded);
			writer.Write(Text ?? "");
		}

		public static AppAnswer ReadDataFrom(BinaryReader reader)
		{
			var id = reader.ReadInt32();
			var succeeded = reader.ReadBoolean();
			var text = reader.ReadString();
			return new AppAnswer(id, succeeded, text);
		}
	}
}
