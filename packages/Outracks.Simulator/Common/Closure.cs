using Uno;
using Uno.Platform;

namespace Outracks.Simulator
{
	// Device code avoids lambdas, so the few closures it needs are written out here.
	public static class Closure
	{
		public static Action Apply<T>(this Action<T> action, T arg)
		{
			return new Apply<T>(action, arg).Execute;
		}

		public static ApplicationStateTransitionHandler ToAppStateChangeHandler(this Action action)
		{
			return new ForgetArgument<ApplicationState>(action).Execute;
		}
	}

	class Apply<T>
	{
		readonly Action<T> _action;
		readonly T _arg;

		public Apply(Action<T> action, T arg)
		{
			_action = action;
			_arg = arg;
		}

		public void Execute()
		{
			_action(_arg);
		}
	}

	public class ForgetArgument<T>
	{
		readonly Action _action;

		public ForgetArgument(Action action)
		{
			_action = action;
		}

		public void Execute(T arg)
		{
			_action();
		}
	}

	public class ForgetArguments<T1, T2>
	{
		readonly Action _action;

		public ForgetArguments(Action action)
		{
			_action = action;
		}

		public void Execute(T1 arg1, T2 arg2)
		{
			_action();
		}
	}
}
