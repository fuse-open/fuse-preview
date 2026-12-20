using Uno;
using Uno.Collections;

namespace Outracks.Simulator.Bytecode
{
	// Finds whether a lambda reads a variable it does not bind itself.
	static class FreeVariables
	{
		public static bool Any(Lambda lambda, List<string> bound)
		{
			var count = bound.Count;
			foreach (var p in lambda.Signature.Parameters)
				bound.Add(p.Name.Name);
			foreach (var l in lambda.LocalVariables)
				bound.Add(l.Variable.Name);

			var any = false;
			foreach (var l in lambda.LocalVariables)
				any = any || Any(l.Expression, bound);
			foreach (var s in lambda.Statements)
				any = any || Any(s, bound);

			while (bound.Count > count)
				bound.RemoveAt(bound.Count - 1);
			return any;
		}

		static bool Any(Statement s, List<string> bound)
		{
			var e = s as Expression;
			if (e != null)
				return Any(e, bound);
			var r = s as Return;
			if (r != null)
				return Any(r.Value, bound);
			return false;
		}

		static bool Any(ImmutableList<Expression> es, List<string> bound)
		{
			foreach (var e in es)
				if (Any(e, bound))
					return true;
			return false;
		}

		static bool Any(Expression e, List<string> bound)
		{
			if (e == null)
				return false;

			var read = e as ReadVariable;
			if (read != null) return !bound.Contains(read.Variable.Name);
			if (e is Literal) return false;
			var lambda = e as Lambda;
			if (lambda != null) return Any(lambda, bound);
			var group = e as MethodGroup;
			if (group != null) return Any(group.Object, bound);
			var inst = e as Instantiate;
			if (inst != null) return Any(inst.Arguments, bound);
			var call = e as CallLambda;
			if (call != null) return Any(call.Lambda, bound) || Any(call.Arguments, bound);
			var stat = e as CallStaticMethod;
			if (stat != null) return Any(stat.Arguments, bound);
			var dyn = e as CallDynamicMethod;
			if (dyn != null) return Any(dyn.Object, bound) || Any(dyn.Arguments, bound);
			if (e is ReadStaticField) return false;
			var rp = e as ReadProperty;
			if (rp != null) return Any(rp.Object, bound);
			var wp = e as WriteProperty;
			if (wp != null) return Any(wp.Object, bound) || Any(wp.Value, bound);
			var ev = e as AddEventHandler;
			if (ev != null) return Any(ev.Object, bound) || Any(ev.Handler, bound);

			// An expression this does not know: assume it reads something.
			return true;
		}
	}
}
