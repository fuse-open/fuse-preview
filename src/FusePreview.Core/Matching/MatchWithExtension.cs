using System;

namespace Outracks
{
	public static class MatchWithExtension
	{

		public static T MatchWith<T, T1, T2>(this IMatchTypes<T1, T2> self, Func<T1, T> a1, Func<T2, T> a2)
            where T1 : class
            where T2 : class
        {
            var t1 = self as T1; if (t1 != null) return a1(t1);
            var t2 = self as T2; if (t2 != null) return a2(t2);
            throw new ArgumentException();
        }
    }



}
