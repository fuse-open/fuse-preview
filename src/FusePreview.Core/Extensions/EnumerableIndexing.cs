using System;
using System.Collections.Generic;
using System.Linq;

namespace Outracks
{
	public static class EnumerableIndexing
	{

		public static bool IsEmpty<T>(this IEnumerable<T> items)
		{
			return !items.Any();
		}
	}
}