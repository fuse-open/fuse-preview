using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
	// A preview whose first build failed, so there is no app to send anything to yet. The project
	// here cannot even be read, so each build is over at once.
	[Collection("Console")]
	public class FirstBuildTests : IDisposable
	{
		readonly string _dir = TempDir.Create();
		readonly long _start = PreviewLog.Since(0).Next;

		public void Dispose() => Directory.Delete(_dir, true);

		async Task<SimulatorServer> StartWithFailingBuild()
		{
			var project = Path.Combine(_dir, "App.unoproj");
			File.WriteAllText(project, "{ not a project");
			var server = new SimulatorServer(new PreviewConnection(FreePort() - 1, false, "token"), project,
				new[] { "android" }, onBuilt: null, nativeBuild: false);
			Assert.False(await server.AllBuilt.WaitAsync(TimeSpan.FromMinutes(1)));
			return server;
		}

		static int FreePort()
		{
			var listener = new TcpListener(IPAddress.Loopback, 0);
			listener.Start();
			var port = ((IPEndPoint)listener.LocalEndpoint).Port;
			listener.Stop();
			return port;
		}

		async Task<bool> Printed(string line, int times = 1)
		{
			for (var i = 0; i < 200; ++i)
			{
				if (PreviewLog.Since(_start).Lines.Count(l => l == line) >= times)
					return true;
				await Task.Delay(100);
			}
			return false;
		}

		[Fact]
		public async Task SavingAnyFileBuildsAgain()
		{
			using (await StartWithFailingBuild())
			{
				File.WriteAllText(Path.Combine(_dir, "MainView.ux"), "<App />");
				Assert.True(await Printed("MainView.ux changed, rebuilding the app"));
				Assert.True(await Printed("The app did not build. Fix it and save to try again."));

				File.WriteAllText(Path.Combine(_dir, "Icon.png"), "");
				Assert.True(await Printed("Icon.png changed, rebuilding the app"));
				Assert.True(await Printed("The app did not build. Fix it and save to try again.", times: 2));

				Assert.True(await Printed("Fix it and save to try again."));
			}
		}
	}
}
