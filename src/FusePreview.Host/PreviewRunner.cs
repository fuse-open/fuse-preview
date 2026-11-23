using System;
using Outracks.Simulator;
using Outracks.Simulator.Protocol;
using Uno.Logging;

namespace Fuse.Preview
{
	// Public entry point for the CLI: build a preview app in-process.
	public static class PreviewRunner
	{
		public static bool Build(string projectPath, string unoVersion, bool verbose)
		{
			var log = new Log(Console.Out, Console.Error);
			var builder = new UnoBuild(unoVersion);

			var result = builder.TryBuild(
				new BuildProject(projectPath, ImmutableList<string>.Empty, false, verbose),
				log);

			if (!result.HasValue)
			{
				Console.Error.WriteLine("Preview build failed.");
				return false;
			}

			Console.WriteLine("Preview build: " + result.Value.Assembly);
			return true;
		}
	}
}
