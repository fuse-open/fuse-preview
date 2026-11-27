using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using Outracks.Simulator;
using Outracks.Simulator.Bytecode;
using Outracks.Simulator.Protocol;

namespace Fuse.Preview
{
	public static class ApplicationClassGenerator
	{
		// The preview app's application class: it connects to this preview's proxy on every
		// address the app may reach this machine on, and proves with the token that it was
		// built for it.
		public static string CreateApplicationClass(string projectPath, IEnumerable<string> defines, string projectName,
			TypeName generatedClassName, PreviewConnection connection)
		{
			return CreateApplicationClass(
				connection
					.AppAddresses()
					.Select(ip => new IPEndPoint(ip, connection.ProxyPort)),
				connection.Token,
				projectPath,
				defines,
				projectName,
				generatedClassName);
		}

		public static IEnumerable<string> Dependencies
		{
			get
			{
				yield return "Fuse.Preview.Core";
				yield return "Outracks.Simulator";
				yield return "UnoCore";
				yield return "Uno.Collections";
				yield return "Uno.Net.Sockets";
			}
		}

		static string CreateApplicationClass(
			IEnumerable<IPEndPoint> proxyEndpoints,
			string token,
			string projectPath,
			IEnumerable<string> defines,
			string projectName,
			TypeName generatedClassName)
		{
			return DefaultUsings.Select(n => "using " + n.FullName + ";").Join("\n") +
@"
namespace " + generatedClassName.ContainingType.Value.FullName + @"
{
	public class " + generatedClassName.Name + @" : Outracks.Simulator.Client.Application
	{
		public GeneratedApplication()
			: base(
				new []
				{" +
					proxyEndpoints.Select(proxy => "new Uno.Net.IPEndPoint(Uno.Net.IPAddress.Parse(" + Literal(proxy.Address.ToString()) + "), " + proxy.Port + ")").Join(", ") +
				@"}," +
				Literal(projectPath) + "," +
				@"new string[]
				{ " +
					defines.Select(Literal).Join(", ") +
				@"}," +
				Literal(token) + ")" + @"
		{
			"+"Runtime.Bundle.Initialize(" + Literal(projectName) + ");\n" + @"
			if defined(CPLUSPLUS)
				Reflection = new NativeReflection(new SimpleTypeMap());
		}
	}
}";
		}

		// A string as an Uno string literal. Paths on Linux and macOS may hold quotes and
		// control characters, which would end the literal or not compile.
		internal static string Literal(string s)
		{
			var literal = new StringBuilder("\"");
			foreach (var c in s)
			{
				switch (c)
				{
					case '\\': literal.Append("\\\\"); break;
					case '"': literal.Append("\\\""); break;
					case '\n': literal.Append("\\n"); break;
					case '\r': literal.Append("\\r"); break;
					case '\t': literal.Append("\\t"); break;
					default:
						if (c < 0x20)
							literal.Append("\\u").Append(((int)c).ToString("x4"));
						else
							literal.Append(c);
						break;
				}
			}
			return literal.Append('"').ToString();
		}

		static IEnumerable<NamespaceName> DefaultUsings
		{
			get
			{
				yield return new NamespaceName("Uno");
				yield return new NamespaceName("Uno.Collections");
				yield return new NamespaceName("Uno.UX");
				yield return new NamespaceName("Uno.IO");
				yield return new NamespaceName("Outracks.Simulator");
				yield return new NamespaceName("Outracks.Simulator.Bytecode");
				yield return new NamespaceName("Outracks.Simulator.Runtime");
				yield return new NamespaceName("Outracks.Simulator.Client");
			}
		}

	}

}
