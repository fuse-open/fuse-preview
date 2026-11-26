using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Outracks.IO
{
	public static class Reading
	{

		/// <exception cref="AggregateException"></exception>
		public static string ReadAllText(this IFileSystem fileSystem, AbsoluteFilePath path, int maxAttempts)
		{
			return RetryLoop.Try(
				maxAttempts,
				() =>
				{
					using (var stream = fileSystem.OpenRead(path))
						return stream.ReadToEnd();
				});
		}

		/// <exception cref="IOException"></exception>
		public static string ReadToEnd(this Stream stream)
		{
			return new StreamReader(stream).ReadToEnd();
		}
	}

}