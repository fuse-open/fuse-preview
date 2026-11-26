using System.IO;
using Outracks.IO;

namespace Outracks.Simulator.Protocol
{
	public class AssemblyBuilt : IBinaryMessage
	{
		public static string MessageType = "AssemblyBuilt";
		public string Type { get { return MessageType; } }
		public AbsoluteFilePath Assembly { get; set; }

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(Assembly.NativePath);
		}
	}
}