using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reactive.Concurrency;
using System.Reactive.Linq;

namespace Outracks
{

	public static class ObservableExtensions
	{

		public static IObservable<TOut> Switch<TIn, TOut>(this IObservable<TIn> self, Func<TIn, IObservable<TOut>> selector)
		{
			return self.Select(selector).Switch();
		}
	}
}