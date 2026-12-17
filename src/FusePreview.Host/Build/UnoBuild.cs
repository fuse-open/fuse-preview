using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Text;
using Outracks;
using Outracks.Simulator.Parser;
using Uno;
using Uno.Build;
using Uno.Build.Targets;
using Uno.Compiler.API.Domain.IL;
using Uno.Compiler.API.Domain.IL.Types;
using Uno.Configuration;
using Uno.Logging;
using Uno.UX.Markup.Reflection;

namespace Fuse.Preview
{
	// Builds the preview app of a project for one target with uno, printing uno's output.
	sealed class UnoBuild
	{
		readonly BuildTarget _target;
		readonly PreviewConnection _connection;
		readonly bool _nativeBuild;

		/// <param name="nativeBuild">False to stop after uno has compiled the project, without
		/// building the app, e.g. for apps that are installed already: the UX is compiled against
		/// the project's types, which this is enough for.</param>
		public UnoBuild(BuildTarget target, PreviewConnection connection, bool nativeBuild = true)
		{
			_target = target;
			_connection = connection;
			_nativeBuild = nativeBuild;
		}

		// The build, whose types the UX is compiled against; None if it failed. onIssue gets
		// the errors and warnings, which are printed with the rest of uno's output too.
		public Optional<ProjectBuild> Build(string projectPath, IReadOnlyList<string> defines, string outputDir,
			Action<BuildIssueDetected> onIssue)
		{
			var built = BuildOnce(projectPath, defines, outputDir, onIssue);
			ReleaseCompilerMemory();
			IdleMemory.ReleaseSoon();
			return built;
		}

		// Kept in its own non-inlined frame so ProjectBuilder, BuildResult, ICompiler and
		// CompilerDataTypeProvider leave the stack completely before ReleaseCompilerMemory runs.
		[MethodImpl(MethodImplOptions.NoInlining)]
		Optional<ProjectBuild> BuildOnce(string projectPath, IReadOnlyList<string> defines, string outputDir,
			Action<BuildIssueDetected> onIssue)
		{
			// uno only animates its steps when it writes to Console.Out itself, so it is told to.
			// Some of uno writes to Log.Default instead, e.g. Xcode signing warnings; sharing its
			// state (which Log exposes as Lock) ends the animated line before those, as in 'uno build'.
			var live = PreviewLog.IsTerminal;
			using (var output = live ? PreviewLog.LiveWriter() : new LineWriter(PreviewLog.Info))
			{
				var log = live
					? new Log(new IssueList(onIssue), output, output, Log.Default.Lock as LogState) { EnableAnimation = true }
					: new Log(new IssueList(onIssue), output);
				try
				{
					var project = PreviewProject.Load(projectPath, defines, outputDir, _connection, out var options);
					ConfigureDesktopOptions(_target, project.Config, options);
					options.NativeBuild = _nativeBuild;
					var result = new ProjectBuilder(log, _target, options).Build(project);
					if (result.ErrorCount == 0)
					{
						var types = SnapshotAndSaveCatalog(projectPath, result.Compiler);
						return new ProjectBuild(projectPath, types);
					}
				}
				catch (SourceException e)
				{
					log.Error(e.Source, null, e.Message);
				}
				catch (Exception e)
				{
					log.Error(e.Message);
				}
				return Optional.None();
			}
		}

		// UnoCore/cil/app.cil.uxl skips AppLoader generation under PREVIEW unless APPTEST is
		// defined, and source checkouts only declare uno.command (not appLoader.*) in
		// fuse-preview/.unoconfig. Populate both for DotNetBuild so *.exe.dll is emitted.
		internal static void ConfigureDesktopOptions(BuildTarget target, UnoConfig config, BuildOptions options)
		{
			if (!(target is DotNetBuild))
				return;

			// UX bytecode can reference types and members only known at run time.
			options.Strip = false;
			if (!options.Defines.Contains("APPTEST"))
				options.Defines.Add("APPTEST");

			var command = config?.GetFullPath("uno.command", false);
			var windows = config?.GetFullPath("appLoader.windows", false);
			ConfigureAppLoaderSettings(command, windows, config?.GetString("appLoader.assembly"), options.Settings);
		}

		internal static void ConfigureAppLoaderSettings(string command, string windows, string assembly,
			IDictionary<string, string> settings)
		{
			if (string.IsNullOrEmpty(windows))
			{
				if (string.IsNullOrEmpty(command))
					return;
				windows = Path.Combine(Path.GetDirectoryName(command), "win");
				if (!Directory.Exists(windows))
					return;
				settings["config.appLoader.windows"] = windows;
			}

			var loader = Path.Combine(windows, "uno-app.dll");
			if (string.IsNullOrEmpty(assembly) && File.Exists(loader))
				settings["config.appLoader.assembly"] = loader;
		}

		// For editors (UxCatalog); a preview works without it.
		static void SaveCatalog(string projectPath, Uno.Compiler.API.ICompiler compiler, IDataTypeProvider types)
		{
			var time = System.Diagnostics.Stopwatch.StartNew();
			try
			{
				UxCatalog.From(compiler, types).Save(UxCatalog.PathFor(projectPath));
				PreviewLog.Debug("Wrote the UX catalog in " + time.ElapsedMilliseconds + " ms");
			}
			catch (Exception e)
			{
				PreviewLog.Debug("Could not write the UX catalog: " + e);
			}
		}

		// Kept in its own non-inlined frame so CompilerDataTypeProvider and Uno's compiler
		// references leave the stack before ReleaseCompilerMemory reclaims them.
		[MethodImpl(MethodImplOptions.NoInlining)]
		static IDataTypeProvider SnapshotAndSaveCatalog(string projectPath, Uno.Compiler.API.ICompiler compiler)
		{
			var types = new CompilerDataTypeProvider(compiler);
			SaveCatalog(projectPath, compiler, types);
			var time = System.Diagnostics.Stopwatch.StartNew();
			var detached = DetachedDataTypeProvider.Snapshot(types, compiler);
			PreviewLog.Debug("Detached UX type metadata in " + time.ElapsedMilliseconds + " ms");
			return detached;
		}

		internal static void ClearStaticTags()
		{
			DataType.Null.Tag = null;
			DataType.Void.Tag = null;
			DataType.Invalid.Tag = null;
			DataType.MethodGroup.Tag = null;
			Function.Null.Tag = null;
		}

		static void ReleaseCompilerMemory()
		{
			ClearStaticTags();
			GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
			GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
		}

		sealed class IssueList : IErrorList
		{
			readonly Action<BuildIssueDetected> _onIssue;

			public IssueList(Action<BuildIssueDetected> onIssue)
			{
				_onIssue = onIssue ?? (_ => { });
			}

			public void AddFatalError(Source src, string code, string msg) => Add(BuildIssueType.FatalError, src, msg);
			public void AddError(Source src, string code, string msg) => Add(BuildIssueType.Error, src, msg);
			public void AddWarning(Source src, string code, string msg) => Add(BuildIssueType.Warning, src, msg);
			public void AddMessage(Source src, string code, string msg) => Add(BuildIssueType.Message, src, msg);

			void Add(BuildIssueType type, Source src, string msg) =>
				_onIssue(new BuildIssueDetected(type, msg, src.ToSourceReference()));
		}

		// Prints what uno writes a line at a time, leaving out blank lines.
		sealed class LineWriter : TextWriter
		{
			readonly Action<string> _print;
			readonly StringBuilder _line = new StringBuilder();

			public LineWriter(Action<string> print)
			{
				_print = print;
			}

			public override Encoding Encoding => Encoding.UTF8;

			// The native build tools' output comes in on other threads.
			public override void Write(char value)
			{
				lock (_line)
				{
					if (value == '\n')
						PrintLine();
					else
						_line.Append(value);
				}
			}

			public override void Write(string value)
			{
				lock (_line)
					foreach (var c in value ?? "")
						Write(c);
			}

			void PrintLine()
			{
				var line = _line.ToString().TrimEnd();
				_line.Clear();
				if (line.Trim().Length > 0)
					_print(line);
			}

			protected override void Dispose(bool disposing)
			{
				lock (_line)
					if (_line.Length > 0)
						PrintLine();
				base.Dispose(disposing);
			}
		}
	}
}
