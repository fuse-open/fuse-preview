using System;
using System.Threading;
using Outracks.Simulator;
using Outracks.Simulator.Protocol;
using Uno.Logging;

namespace Fuse.Preview
{
	// Public entry point for the CLI: build a preview app in-process.
	public static class PreviewRunner
	{
		public static bool Build(string projectPath, string unoVersion, bool verbose, string target = "dotnet")
		{
			var log = new Log(Console.Out, Console.Error);
			var builder = new UnoBuild(unoVersion, TargetFor(target));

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

		static Uno.Build.BuildTarget TargetFor(string target)
		{
			switch (target)
			{
				case "android": return PreviewTarget.Android;
				case "android-emu": return PreviewTarget.AndroidEmu;
				default: return PreviewTarget.DotNet;
			}
		}

		// Starts the proxy the preview app connects to, registers this project with
		// it, and waits for Ctrl+C.
		public static void StartHost(int port, string projectPath, string[] defines)
		{
			using (var proxy = ProxyServer.Start(msg => Console.WriteLine(msg)))
			using (var server = new SimulatorServer(port + 1, projectPath, "dev", msg => Console.WriteLine(msg)))
			{
				proxy.AddProject(port + 1, "", projectPath, defines);
				Console.WriteLine("Proxy listening on port " + port + ", host on " + (port + 1) + " (Ctrl+C to stop)");

				using (var stop = new ManualResetEventSlim())
				{
					Console.CancelKeyPress += (s, e) => { e.Cancel = true; stop.Set(); };
					stop.Wait();
				}
			}
		}
	}
}
