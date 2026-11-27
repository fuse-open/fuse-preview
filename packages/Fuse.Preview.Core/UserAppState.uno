using Uno;
using Uno.IO;
using Uno.Collections;
using Fuse;
using Uno.Diagnostics;
using Uno.UX;
using Fuse.Controls;
using Fuse.Elements;

namespace Outracks.Simulator.Client
{
	using Bytecode;
	using Protocol;
	using Runtime;

	sealed class UserAppState
	{
		// What the previewed UX sets on the app, to undo it before the UX runs again.
		public readonly float4 Background;
		public readonly Node[] Children;
		public readonly Resource[] Resources;

		public UserAppState(float4 background, Node[] children, Resource[] resources)
		{
			Background = background;
			Children = children;
			Resources = resources;
		}

		public static UserAppState Default { get; set; }

		public static UserAppState Save(FakeApp app)
		{
			return new UserAppState(
				app.Background,
				app.Children.ToArray(),
				app.Resources.ToArray());
		}

		public void ApplyTo(FakeApp app)
		{
			if (app.Background != Background) app.Background = Background;
			SetIfNotEqual(app.Children, Children);
			SetIfNotEqual(app.Resources, Resources);
		}

		static void SetIfNotEqual<T>(IList<T> list, T[] elements)
		{
			if (!SequenceEquals(list, elements))
				SetSequence(list, elements);
		}

		static void SetSequence<T>(IList<T> list, T[] elements)
		{
			list.Clear();
			list.AddRange(elements);
		}

		static bool SequenceEquals<T>(IList<T> left, T[] right)
		{
			if (left.Count != right.Length) 
				return false;

			for (int i = 0; i < right.Length; i++)
			{
				if ((object)left[i] != (object)right[i]) 
					return false;
			}
			return true;
		}
	}
}
