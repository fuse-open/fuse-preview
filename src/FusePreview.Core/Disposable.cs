using System;
using System.Collections.Generic;
using System.Linq;

namespace Outracks
{
	public static class Disposable
	{

		public static IDisposable Empty
		{
			get { return System.Reactive.Disposables.Disposable.Empty; }
		}
	}
}