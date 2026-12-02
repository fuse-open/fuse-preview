using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using Outracks;
using Outracks.Simulator;
using Outracks.Simulator.Bytecode;
using Outracks.Simulator.CodeGeneration;
using Outracks.Simulator.Parser;
using Outracks.Simulator.Protocol;
using Outracks.Simulator.UXIL;
using Uno.UX.Markup.Common;
using Uno.UX.Markup.UXIL;

namespace Fuse.Preview
{
	// Compiles the project's UX into the bytecode the preview apps run, against the types of a
	// build of the app. One compile at a time: the parser and code generator keep caches that
	// assume single-threaded use, and every connected app compiles the same UX.
	sealed class UxCompiler : IDisposable
	{
		readonly object _lock = new object();
		readonly ScriptTranspiler _transpiler = new ScriptTranspiler();

		// Also transpiles the FuseJS files sent to apps, so one node process serves them all.
		public IScriptTranspiler Transpiler => _transpiler;
		ProjectBuild _build;
		UxParser _parser;

		// The bytecode, or None with the reasons added to issues.
		public Optional<ProjectBytecode> Compile(ProjectBuild build, System.Collections.Immutable.ImmutableList<UxFileContents> files, List<BuildIssueDetected> issues)
		{
			lock (_lock)
			{
				if (_build != build)
				{
					_build = build;
					_parser = new UxParser(build.Project, new GhostCompilerFactory(build.TypeInfo), _transpiler);
				}

				Project markup;
				try
				{
					markup = _parser.Parse(files, new IssueLog(issues));
				}
				catch (Exception)
				{
					// The parser reports what is wrong before it throws.
					return Optional.None();
				}

				try
				{
					return Generate(markup, build);
				}
				catch (Exception e)
				{
					issues.Add(new BuildIssueDetected(BuildIssueType.Error, PreviewLog.Trace ? e.ToString() : e.Message, Optional.None()));
					return Optional.None();
				}
			}
		}

		static ProjectBytecode Generate(Project markup, ProjectBuild build)
		{
			var projectDirectory = Path.GetDirectoryName(build.Project);
			var dependencies = markup.RootClasses
				.SelectMany(node => ImportExpression.FindFiles(node, projectDirectory))
				.Distinct()
				.ToList();

			var ctx = new Context(
				names: new UniqueNames(),
				projectDirectory: projectDirectory,
				typesDeclaredInUx: markup
					.AllNodesInProject()
					.OfType<ClassNode>()
					.Where(c => c.Simulate)
					.Select(c => c.GetTypeName())
					.ToImmutableHashSet());

			return new ProjectBytecode(markup.GenerateGlobalScopeConstructor(ctx), dependencies);
		}

		sealed class IssueLog : IMarkupErrorLog
		{
			readonly List<BuildIssueDetected> _issues;

			public IssueLog(List<BuildIssueDetected> issues)
			{
				_issues = issues;
			}

			public void ReportError(string message) => Add(BuildIssueType.Error, message, Optional.None());
			public void ReportWarning(string message) => Add(BuildIssueType.Warning, message, Optional.None());
			public void ReportError(string path, int line, string message) => Add(BuildIssueType.Error, WithStack(message), At(path, line));
			public void ReportWarning(string path, int line, string message) => Add(BuildIssueType.Warning, message, At(path, line));

			void Add(BuildIssueType type, string message, Optional<SourceReference> source) =>
				_issues.Add(new BuildIssueDetected(type, message, source));

			static Optional<SourceReference> At(string path, int line) =>
				new SourceReference(path, new TextPosition(new LineNumber(line), new CharacterNumber(1)));

			// The ported parser drops the exception, so its stack is the only way back to the throw site.
			static string WithStack(string message) =>
				PreviewLog.Trace ? message + Environment.NewLine + Environment.StackTrace : message;
		}

		// Stops the transpiler, if it was started.
		public void Dispose()
		{
			_transpiler.Dispose();
		}
	}
}
