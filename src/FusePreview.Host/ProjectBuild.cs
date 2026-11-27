using Uno.UX.Markup.Reflection;

namespace Outracks.Simulator.Parser
{
	// A successful build of the app: the types the UX is compiled against.
	public sealed class ProjectBuild
	{
		public readonly string Project;
		public readonly IDataTypeProvider TypeInfo;

		public ProjectBuild(string project, IDataTypeProvider typeInfo)
		{
			Project = project;
			TypeInfo = typeInfo;
		}
	}
}
