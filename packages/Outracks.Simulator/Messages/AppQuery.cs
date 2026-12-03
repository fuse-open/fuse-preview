using System;
using System.IO;
using Uno;

namespace Outracks.Simulator.Protocol
{
	// A question about the running app, or something to do in it, of one of the kinds below:
	// its element tree (Tree), one element (Inspect), the result of some JavaScript, a change to
	// an element (Set), a tap... A control tool sends it to the host, which passes it to the app
	// that connected first, with an Id of its own; the app answers with an AppAnswer of that Id.
	// Apps that do not know a kind answer that they cannot.
	public sealed class AppQuery : IBinaryMessage
	{
		public static readonly string MessageType = "AppQuery";

		// Argument: "all" to include nodes that are not drawn (triggers, behaviors...), or
		// "actionable" for what can be acted on or read, as {"w","h","items":[...],"hidden":n}.
		public const string Tree = "tree";
		// Argument: a path from the tree ("0/2/1"), a UX file and line ("MainView.ux:12"), a
		// ux:Name ("#menu"), or the text an element shows, in quotes ("\"Sign in\"").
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
		// A tap, as a finger's: pressed and released 50 ms later. Argument: where, as an element
		// as for Inspect (its middle), or a point in the app in points ("120,340"), as Screenshot
		// draws it; then lines of name=value: hold=<seconds> for a long press.
		public const string Tap = "tap";
		// Argument: where the finger starts, as for Tap ("" for the middle of the app), then lines
		// of name=value: direction=up|down|left|right (the way the finger moves), distance=<points>,
		// seconds=<how long the move takes>.
		public const string Swipe = "swipe";
		// Argument: an element, as for Inspect ("" for the first ScrollView), then lines of
		// name=value: direction=up|down|left|right and amount=<points> to scroll that way, or no
		// direction to scroll the element into the middle of its ScrollView.
		public const string Scroll = "scroll";
		// Waits until an element shows. Argument: an element, as for Inspect, then lines of
		// name=value: gone=true to wait for it to go instead, seconds=<at most> (default 5).
		// With no element, waits for the app to settle: nothing moving or changing.
		public const string Wait = "wait";
		// Argument: a TextInput, as for Inspect, a newline, then the text it gets as its value.
		public const string TypeText = "type";
		// The app as it looks now, one pixel a point: a PNG in base64.
		public const string Screenshot = "screenshot";
		// Answered by the host, not an app: what the preview printed, as JSON
		// {"next":n,"lines":[...]}. Argument: the number of the first line wanted ("" or "0" for
		// all it kept); pass the answer's next to get only the lines after it.
		public const string Log = "log";
		// Answered by the host, not an app: the requests the apps made, as the dashboard's Network
		// tab shows them, without headers and bodies: JSON {"change","missing","requests":[...]}.
		// Argument: "since=<change>" for those changed after an answer's change, or
		// "id=<app>/<id>" for one request in full. Asking keeps the apps reporting requests.
		public const string Network = "network";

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

	// An app's answer to the AppQuery with the same Id: JSON for Tree, Inspect and Stats, the
	// result as text for JavaScript, a PNG in base64 for Screenshot, what was done for the
	// rest, or, when it did not succeed, why.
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
