using System;
using Outracks.IO;
using Uno.Build;
using Uno.Compiler.Backends.CIL;
using Uno.UX.Markup.Reflection;

namespace Fuse.Preview
{
	class CilBackendEarlyOut : Exception
	{
	}

	public class LocalBuild
	{
		readonly BuildResult _buildResult;
		public readonly AbsoluteFilePath Path;

		public LocalBuild(BuildResult buildResult, AbsoluteFilePath path)
		{
			_buildResult = buildResult;
			Path = path;
		}

		public AbsoluteFilePath SaveSimulatorMetadata(IFileSystem fileSystem)
		{
			var cilBackend = (CilResult)_buildResult.BackendResult;
			if (cilBackend == null)
				throw new CilBackendEarlyOut();

			return AbsoluteFilePath.Parse(Outracks.Simulator.Client.DotNetBuild.SaveMetadata(_buildResult));
		}

		public IDataTypeProvider GetTypeInformation()
		{
			return new CompilerDataTypeProvider(_buildResult.Compiler);
		}
	}
}
