using Uno.Collections;

namespace Outracks.Simulator.Runtime
{
	public static class Bundle
	{
		static Uno.IO.Bundle _bundle;
		public static void Initialize(string projectName)
		{
			_bundle = Uno.IO.Bundle.Get(projectName);
		}

		extern(PREVIEW)
		public static void AddOrUpdateFile(string projectRelativeFilePath, byte[] data)
		{
			// Must change TypeScript extension to JavaScript for Fuselibs to pick it up.
			if (projectRelativeFilePath.EndsWith(".ts"))
				projectRelativeFilePath = projectRelativeFilePath.Substring(0, projectRelativeFilePath.Length - 3) + ".js";

			foreach (var existingFile in _bundle.Files)
			{
				if (existingFile.SourcePath == projectRelativeFilePath)
				{
					existingFile.Update(data);
					return;
				}
			}

			_bundle.CreateFile(projectRelativeFilePath, data);
		}
	}
}
