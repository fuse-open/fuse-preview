using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
	[Collection("Alone")]
	public class BusyThreadPoolTests
	{
		// While the processor is busy the thread pool gets no more threads, which the limit stands for.
		[Fact]
		public void TheClientConnectsWithoutTheThreadPool()
		{
			var dir = TempDir.Create();
			var project = Path.Combine(dir, "App.unoproj");
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			PreviewConnection.TokenFor(project);
			File.WriteAllText(PreviewConnection.HostFileFor(project), ((IPEndPoint)listener.LocalEndpoint).Port.ToString());

			ThreadPool.GetMaxThreads(out var workers, out var ports);
			ThreadPool.GetMinThreads(out var limit, out _);
			var done = new ManualResetEvent(false);
			var blocked = 0;
			try
			{
				Assert.True(ThreadPool.SetMaxThreads(limit, ports));
				for (var i = 0; i < limit; i++)
					ThreadPool.QueueUserWorkItem(_ => { Interlocked.Increment(ref blocked); done.WaitOne(); });

				// The test runner can have some of the threads, so not all of these start.
				for (var before = -1; before != Volatile.Read(ref blocked);)
				{
					before = Volatile.Read(ref blocked);
					Thread.Sleep(300);
				}

				// Nobody answers the client, which it only notices once it is connected.
				var e = Assert.Throws<PreviewControlException>(() => PreviewControlClient.Connect(project, TimeSpan.FromSeconds(1)));
				Assert.Contains("is answering on port", e.Message);
			}
			finally
			{
				ThreadPool.SetMaxThreads(workers, ports);
				done.Set();
				listener.Stop();
				Directory.Delete(dir, true);
			}
		}
	}
}
