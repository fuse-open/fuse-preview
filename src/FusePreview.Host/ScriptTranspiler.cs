using System;
using System.Collections.Generic;
using System.IO;
using Outracks.Simulator.Parser;
using Uno.Build.FuseJS;
using Uno.Configuration;
using Uno.Logging;

namespace Fuse.Preview
{
	// Fuse's transpiler (@fuse-open/transpiler, Babel run by node), as a build uses it, started
	// when first needed. Its output has an inline source map, so a debugger (Safari's Web
	// Inspector) shows the TypeScript as written. The same code gives the same output, so the
	// last results are kept: UX compiles again on every save. One call at a time.
	sealed class ScriptTranspiler : IScriptTranspiler, IDisposable
	{
		const int CacheSize = 200;

		readonly object _lock = new object();
		readonly StringWriter _errors = new StringWriter();
		readonly Dictionary<string, string> _cache = new Dictionary<string, string>();
		readonly Queue<string> _cached = new Queue<string>();
		LazyTranspiler _transpiler;

		public bool TryTranspile(string filename, string code, out string output, out string error)
		{
			lock (_lock)
			{
				error = null;
				var key = filename + "\n" + code;
				if (_cache.TryGetValue(key, out output))
					return true;

				try
				{
					// The transpiler says why it failed in its log.
					_transpiler ??= new LazyTranspiler(new Log(TextWriter.Null, _errors), UnoConfig.Current);
					_errors.GetStringBuilder().Clear();
					if (_transpiler.TryTranspile(filename, code, out output))
					{
						Remember(key, output);
						return true;
					}
					error = Clean(_errors.ToString());
				}
				catch (Exception e)
				{
					error = (e.InnerException ?? e).Message;
				}
				output = null;
				if (string.IsNullOrEmpty(error))
					error = "the transpiler did not say why.";
				return false;
			}
		}

		void Remember(string key, string output)
		{
			_cache[key] = output;
			_cached.Enqueue(key);
			if (_cached.Count > CacheSize)
				_cache.Remove(_cached.Dequeue());
		}

		// "error: /path/Main.ts: Unexpected token (3:4)" without the log's prefix.
		static string Clean(string text)
		{
			text = text.Trim();
			return text.StartsWith("error:", StringComparison.OrdinalIgnoreCase) ? text.Substring("error:".Length).Trim() : text;
		}

		public void Dispose()
		{
			lock (_lock)
				_transpiler?.Dispose();
		}
	}
}
