using System;
using System.Text;
using Outracks.Simulator.Parser;
using Xunit;

namespace FusePreview.Tests
{
	// Inline <TypeScript>: where its errors are reported, and its source map, which has to skip
	// the blank lines Fuse runs inline code after.
	public class ScriptTranspileTests
	{
		const string Prefix = "//# sourceMappingURL=data:application/json;charset=utf-8;base64,";

		static string WithMap(string code, string mapJson) =>
			code + "\n" + Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(mapJson));

		static string MapOf(string code)
		{
			var start = code.LastIndexOf(Prefix, StringComparison.Ordinal) + Prefix.Length;
			return Encoding.UTF8.GetString(Convert.FromBase64String(code.Substring(start).Trim()));
		}

		[Fact]
		public void AnErrorIsReportedAtItsLineInTheUxFile()
		{
			Assert.Equal(4, UxParser.ErrorLine("/app/MainView.ux@3.ts: Unexpected token (2:18)\n\n  1 |\n> 2 | const x: = 1;", 3));
		}

		[Fact]
		public void AnErrorWithoutAPositionIsReportedAtTheTag()
		{
			Assert.Equal(3, UxParser.ErrorLine("the transpiler did not say why.", 3));
		}

		[Fact]
		public void TheSourceMapSkipsTheLinesBeforeTheTag()
		{
			var code = WithMap("var x = 1;", "{\"version\":3,\"sources\":[\"MainView.ux@3.ts\"],\"mappings\":\"AAAA\"}");
			var shifted = UxParser.ShiftSourceMap(code, 2);
			Assert.StartsWith("var x = 1;\n", shifted);
			Assert.Contains("\"mappings\":\";;AAAA\"", MapOf(shifted));
		}

		[Fact]
		public void CodeOnTheFirstLineOrWithoutAMapIsLeftAsItIs()
		{
			var code = WithMap("var x = 1;", "{\"mappings\":\"AAAA\"}");
			Assert.Equal(code, UxParser.ShiftSourceMap(code, 0));
			Assert.Equal("var x = 1;", UxParser.ShiftSourceMap("var x = 1;", 5));
		}
	}
}
