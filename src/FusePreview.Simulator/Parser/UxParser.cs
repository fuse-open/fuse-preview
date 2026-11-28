using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using Outracks.Simulator.Protocol;
using Uno.UX.Markup;
using Uno.UX.Markup.Common;
using Uno.UX.Markup.Reflection;
using Uno.UX.Markup.UXIL;

namespace Outracks.Simulator.Parser
{
	public class UxParser
	{
		readonly string _project;
		readonly GhostCompilerFactory _ghostCompilerFactory;
		readonly IScriptTranspiler _transpiler;

		/// <param name="transpiler">For <TypeScript> and <JavaScript Transpile="true">; without
		/// one their code is left as written.</param>
		public UxParser(
			string project,
			GhostCompilerFactory ghostCompilerFactory,
			IScriptTranspiler transpiler = null)
		{
			_project = project;
			_ghostCompilerFactory = ghostCompilerFactory;
			_transpiler = transpiler;
		}

		/// <exception cref="UserCodeContainsErrors"></exception>
		public Project Parse(System.Collections.Immutable.ImmutableList<UxFileContents> documents, IMarkupErrorLog reporter)
		{
			try
			{
				var ghostCompiler = _ghostCompilerFactory.CreateGhostCompiler(documents);
				var docs = Parse(documents, ghostCompiler, reporter);
				return docs;
			}
			catch (InvalidMarkup e)
			{
				reporter.ReportError(e.File, e.Position.HasValue ? e.Position.Value.Line : 1, e.Message);
				throw;
			}
			catch (CyclicClassHierarchy)
			{
				reporter.ReportError("UX class hierarchy contains cycles");
				throw;
			}
			catch (UnknownBaseClass e)
			{
				reporter.ReportError(e.DeclaringFile, 1, "Unknown base class " + e.BaseClassName + " for class " + e.DeclaredClassName + " (a class in .uno code is known once the app has been rebuilt with it)");
				throw;
			}
			catch (UnknownMemberType e)
			{
				reporter.ReportError(e.DeclaringFile, 1, "Unknown type " + e.TypeName + " for member "+ e.MemberName+" in " + e.DeclaringClassName + ".");
				throw;
			}
			catch(TypeNameCollision e)
			{
				reporter.ReportError("Multiple definitions of type " + e.TypeName + " in project");
				throw;
			}
			catch (UnknownError e)
			{
				reporter.ReportError(e.Message);
				throw;
			}
		}

		/// <exception cref="UserCodeContainsErrors"></exception>
		Project Parse(IEnumerable<UxFileContents> documents, IDataTypeProvider ghostCompiler, IMarkupErrorLog log)
		{
			try
			{
				var markupErrorLog = new HasErrorsErrorLogWrapper(log);

				var result = Compiler.Compile(
					ghostCompiler,
					documents.Select(x => new Compiler.UXSource(x.Path, x.Contents)),
					Path.GetDirectoryName(_project),
					"Project",
					null,
					markupErrorLog);

				if (result == null)
					throw new UserCodeContainsErrors();

				if (markupErrorLog.HasErrors)
					throw new UserCodeContainsErrors();

				if (_transpiler != null && !TranspileScripts(result, log))
					throw new UserCodeContainsErrors();

				return result;

			}
			catch (UserCodeContainsErrors)
			{
				throw;
			}
			catch (XmlException e)
			{
				throw new InvalidMarkup(
					e.SourceUri,
					new TextPosition(new LineNumber(e.LineNumber + 1), new CharacterNumber(e.LinePosition + 1)),
					e.Message);
			}
			catch (MarkupException e)
			{
				throw new InvalidMarkup(
					e.Source,
					Optional.None(),
					e.Message);
			}
			catch (Exception e)
			{
				throw new UnknownError(e.Message);
			}
		}

		// As Uno's UX processor does in a build: the code of each <TypeScript>, and of each
		// <JavaScript Transpile="true">, is transpiled, named after its UX file and line
		// ("MainView.ux@3.ts"). False when one does not transpile, with why reported at its line.
		bool TranspileScripts(Project project, IMarkupErrorLog log)
		{
			var succeeded = true;
			var projectDirectory = Path.GetDirectoryName(Path.GetFullPath(_project));
			foreach (var document in project.Documents.Values)
				foreach (var node in document.NodesInDocumentOrder)
				{
					var tag = node as NewObjectNode;
					if (tag == null)
						continue;

					var isJavaScript = tag.DataType.QualifiedName == "Fuse.Reactive.JavaScript";
					var isTypeScript = tag.DataType.QualifiedName == "Fuse.Reactive.TypeScript";
					if (!isTypeScript && !(isJavaScript && IsTrue(Property(tag, "Transpile"))))
						continue;

					var codeProperty = Property(tag, "Code");
					var code = codeProperty?.Value as Uno.UX.Markup.String;
					if (code == null)
						continue;

					var file = code.Source.FileName;
					var name = Path.GetRelativePath(projectDirectory, Path.GetFullPath(file)).Replace('\\', '/')
						+ "@" + code.Source.LineNumber + (isTypeScript ? ".ts" : ".js");

					string output, error;
					if (_transpiler.TryTranspile(name, code.Value, out output, out error))
						codeProperty.Value = new Uno.UX.Markup.String(ShiftSourceMap(output, code.Source.LineNumber - 1), code.Source);
					else
					{
						log.ReportError(file, ErrorLine(error, code.Source.LineNumber), (isTypeScript ? "TypeScript" : "JavaScript") + " does not transpile: " + error);
						succeeded = false;
					}
				}
			return succeeded;
		}

		// Babel says where in the script ("Unexpected token (2:18)"); the script's line 1 is the
		// tag's line.
		internal static int ErrorLine(string error, int tagLine)
		{
			var firstLine = error.Split('\n')[0];
			var match = System.Text.RegularExpressions.Regex.Match(firstLine, @"\((\d+):\d+\)\s*$");
			return match.Success ? tagLine + int.Parse(match.Groups[1].Value) - 1 : tagLine;
		}

		const string InlineSourceMap = "//# sourceMappingURL=data:application/json;charset=utf-8;base64,";

		// Fuse runs inline code after as many blank lines as its UX line has before it, so that
		// errors give UX lines (ScriptModule.Evaluate in fuselibs). The source map has to skip
		// those lines too, or a debugger shows each line that many lines too early. A map that
		// is not where Babel puts it is left as it is.
		internal static string ShiftSourceMap(string code, int lines)
		{
			var start = code.LastIndexOf(InlineSourceMap, StringComparison.Ordinal);
			if (lines <= 0 || start < 0)
				return code;
			try
			{
				var end = start + InlineSourceMap.Length;
				while (end < code.Length && !char.IsWhiteSpace(code[end]))
					end++;
				var map = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(code.Substring(start + InlineSourceMap.Length, end - start - InlineSourceMap.Length)));
				const string mappings = "\"mappings\":\"";
				var at = map.IndexOf(mappings, StringComparison.Ordinal);
				if (at < 0)
					return code;
				map = map.Insert(at + mappings.Length, new string(';', lines));
				return code.Substring(0, start) + InlineSourceMap + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(map)) + code.Substring(end);
			}
			catch (FormatException)
			{
				return code;
			}
		}

		static bool IsTrue(AtomicProperty property)
		{
			var value = property?.Value as Uno.UX.Markup.Bool;
			return value != null && value.Value;
		}

		static AtomicProperty Property(Node node, string name)
		{
			return node.AtomicProperties.FirstOrDefault(p => p.Facet.Name == name);
		}
	}
}