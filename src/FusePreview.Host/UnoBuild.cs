using System;
using System.Threading;
using Outracks;
using Outracks.IO;
using Outracks.Simulator.Parser;
using Outracks.Simulator.Protocol;
using Uno;
using Uno.Build;
using Uno.Build.Packages;
using Uno.Build.Targets;
using Uno.IO;
using Uno.Logging;
using LogLevel = Uno.Logging.LogLevel;

namespace Fuse.Preview
{
	public class UnoBuild : ISimulatorBuilder
	{
		#pragma warning disable 0414
		LockFile lockFile = null;
		#pragma warning restore 0414
		readonly BuildTarget _target;

		public UnoBuild(string version) : this(version, PreviewTarget.DotNet) { }

		public UnoBuild(string version, BuildTarget target, int proxyPort = ProxyServer.DefaultPort)
		{
			_target = target;
			_fileSystem = new Shell();
			var cacheCleaner = new CacheCleaner(_fileSystem, version);
			_simulatorBuilder = new SimulatorBuilder(_fileSystem, cacheCleaner, isHost: true, registerLock: (e) => lockFile = e, proxyPort: proxyPort);
		}

		readonly SimulatorBuilder _simulatorBuilder;
		readonly IFileSystem _fileSystem;

		public Optional<ProjectBuild> TryBuild(BuildProject args, Log logger)
		{
			try
			{
				// Without directToDevice the iOS target defers to Xcode instead of
				// producing a bundle we can install.
				var project = _simulatorBuilder.CreateSimulatorProject(args, _target, true, false);

				var projectBuilder = new ProjectBuilder(logger, _target, project.Options);

				if (project.IsVerboseBuild)
					logger.Level = LogLevel.Verbose;

				var buildResult = projectBuilder.Build(project.Project);

				if (buildResult.ErrorCount != 0)
				{
					return Optional.None();
				}

				var b = new LocalBuild(buildResult, AbsoluteFilePath.Parse(args.ProjectPath));

				// Simulator metadata only exists for the CIL backend; device builds
				// do not run the app locally, so the assembly path stands in.
				var metadata = _target.Identifier == PreviewTarget.DotNet.Identifier
					? b.SaveSimulatorMetadata(_fileSystem).NativePath
					: b.Path.NativePath;

				return new ProjectBuild(b.Path.NativePath, metadata, b.GetTypeInformation());
			}
			catch (ThreadAbortException)
			{
			}
			catch (SourceException e)
			{
				logger.Error(e.Source, null, e.Message);
			}
			catch (Exception e)
			{
				logger.Error(e.Message);
			}
			return Optional.None();
		}
	}
}
