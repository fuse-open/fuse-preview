using Uno;
using Uno.UX;
using Uno.Collections;
using Fuse;
using Fuse.Controls;
using Fuse.Elements;
using Fuse.Scripting;

namespace Outracks.Simulator.Client
{
	using Protocol;

	// Runs JavaScript that 'fuse-preview js' sends, in the global scope, so variables it declares
	// are there for the next run, as in a console; require() is made global for it, to reach
	// FuseJS modules and the app's own files. Each run is a JavaScript element in a collapsed
	// panel of the preview's root, outside the app's tree, so its exports never become data
	// of the app. It answers through this native module, then is removed. The network log
	// reports requests through it too (network).
	sealed class PreviewConsole : NativeModule
	{
		static PreviewConsole _instance;
		static readonly Dictionary<int, Panel> _running = new Dictionary<int, Panel>();

		PreviewConsole()
		{
			Resource.SetGlobalKey(this, "FusePreview/Console");
			AddMember(new NativeFunction("answer", (NativeCallback)OnAnswer));
			AddMember(new NativeFunction("network", (NativeCallback)OnNetwork));
		}

		public static void Evaluate(int id, string code)
		{
			if (_instance == null)
				_instance = new PreviewConsole();

			var host = new Panel();
			host.Visibility = Visibility.Collapsed;
			// A module belongs to an object, as a ux:Class's to its instance: here the panel.
			var names = new NameTable(null, new string[0]);
			names.This = host;
			var script = new Fuse.Reactive.JavaScript(names);
			script.Code = Script(id, code);
			// Modules need a file name; one at the project's root makes require('./data.js') work.
			script.FileName = "fuse-preview-console.js";
			host.Children.Add(script);
			_running[id] = host;
			Application.Instance.Children.Add(host);
		}

		// Runs code without answering anyone, e.g. to set up the network log.
		public static void Run(string code)
		{
			Evaluate(NoAnswer, code);
		}

		const int NoAnswer = 0;

		// Shows the result as JSON where it can, and waits for a promise.
		static string Script(int id, string code)
		{
			return
				"var __preview = require('FusePreview/Console');\n" +
				"var __global = (function() { return this; })();\n" +
				"if (typeof __global.require === 'undefined') __global.require = require;\n" +
				"(function() {\n" +
				"  function show(v) {\n" +
				"    if (v === undefined) return 'undefined';\n" +
				"    if (typeof v === 'function') return v.toString();\n" +
				"    if (v && typeof v.subscribe === 'function' && 'value' in v) return 'Observable ' + show(v.value);\n" +
				"    try { var s = JSON.stringify(v, null, 2); return s === undefined ? String(v) : s; } catch (e) { return String(v); }\n" +
				"  }\n" +
				"  var result;\n" +
				"  try { result = (0, eval)(" + AppQueries.Quote(code) + "); }\n" +
				"  catch (e) { __preview.answer(" + id + ", false, String(e)); return; }\n" +
				"  if (result && typeof result.then === 'function')\n" +
				"    result.then(function(v) { __preview.answer(" + id + ", true, show(v)); }, function(e) { __preview.answer(" + id + ", false, String(e)); });\n" +
				"  else\n" +
				"    __preview.answer(" + id + ", true, show(result));\n" +
				"})();\n";
		}

		// On the JavaScript thread.
		object OnAnswer(Fuse.Scripting.Context context, object[] args)
		{
			var id = (int)Fuse.Marshal.ToDouble(args[0]);
			if (id != NoAnswer)
				AppQueries.Send(id, Fuse.Marshal.ToBool(args[1]), args[2] as string ?? "");
			else if (!Fuse.Marshal.ToBool(args[1]))
				Uno.Diagnostics.Log.Error("fuse-preview could not run its JavaScript: " + (args[2] as string));
			UpdateManager.PostAction(new Removal(id).Run);
			return null;
		}

		// On the JavaScript thread: a request starting or ending, as JSON, for the dashboard.
		object OnNetwork(Fuse.Scripting.Context context, object[] args)
		{
			var json = args.Length > 0 ? args[0] as string : null;
			if (json != null)
				Application.Instance.SendToHost(new AppNetwork(json));
			return null;
		}

		sealed class Removal
		{
			readonly int _id;

			public Removal(int id)
			{
				_id = id;
			}

			public void Run()
			{
				Panel host;
				if (!_running.TryGetValue(_id, out host))
					return;
				_running.Remove(_id);
				Application.Instance.Children.Remove(host);
			}
		}
	}
}
