using System.Linq;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	// The debugging aids the apps can show (PreviewCommand.Bounds...), as commands name them.
	public static class Tools
	{
		public static readonly string[] All =
		{
			PreviewCommand.Bounds, PreviewCommand.Performance, PreviewCommand.Triggers, PreviewCommand.Network,
		};

		// "bounds-on" is Bounds, on.
		public static bool Parse(string command, out string tool, out bool on)
		{
			on = command.EndsWith(PreviewCommand.OnSuffix);
			var suffix = on ? PreviewCommand.OnSuffix : PreviewCommand.OffSuffix;
			tool = command.EndsWith(suffix) ? command.Substring(0, command.Length - suffix.Length) : null;
			return tool != null && All.Contains(tool);
		}

		public static string Describe(string tool) =>
			tool == PreviewCommand.Bounds ? "Layout bounds"
			: tool == PreviewCommand.Performance ? "The frame rate counter"
			: tool == PreviewCommand.Triggers ? "The trigger log"
			: tool == PreviewCommand.Network ? "The network log"
			: tool;
	}
}
