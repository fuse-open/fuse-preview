namespace Outracks.Simulator.Parser
{
	// Turns TypeScript and modern JavaScript into what Fuse runs, with an inline source map, so
	// a debugger shows the code as written. filename's extension (.ts or .js) says which it is.
	public interface IScriptTranspiler
	{
		/// <param name="error">Why not, when it returns false.</param>
		bool TryTranspile(string filename, string code, out string output, out string error);
	}
}
