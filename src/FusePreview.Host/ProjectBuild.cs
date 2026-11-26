using System.IO;
using Uno.UX.Markup.Reflection;

namespace Outracks.Simulator.Parser
{
	public class ProjectBuild : IBinaryMessage
	{
		public static readonly string MessageType = "BuiltAssembly";

		public readonly string Project;
		public readonly string Assembly;
		public readonly IDataTypeProvider TypeInfo;

		public ProjectBuild(
			string project,
			string assembly,
			IDataTypeProvider typeInfo)
		{
			Project = project;
			Assembly = assembly;
			TypeInfo = typeInfo;
		}

		public string Type { get { return MessageType; } }

		public void WriteDataTo(BinaryWriter writer)
		{
			writer.Write(Assembly);
		}
	}
}