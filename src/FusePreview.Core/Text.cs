using System;
using System.Reactive.Linq;

namespace Outracks
{

	public struct Text : IObservable<string>
	{
		public static Text operator +(Text left, Text right)
		{
			return new Text(Observable.CombineLatest(left, right, (l, r) => l + r));
		}

		public static implicit operator Text(string constant)
		{
			return new Text(Observable.Return(constant));
		}

		readonly IObservable<string> _observable;

		internal Text(IObservable<string> observable)
		{
			_observable = observable;
		}

		public IDisposable Subscribe(IObserver<string> observer)
		{
			if (_observable == null)
			{
				observer.OnNext("");
				observer.OnCompleted();
				return Disposable.Empty;
			}

			return _observable.Subscribe(observer);
		}
	}
}
