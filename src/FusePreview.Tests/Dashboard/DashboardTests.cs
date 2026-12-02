using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using Fuse.Preview;
using Outracks.Simulator.Protocol;
using Xunit;

namespace FusePreview.Tests
{
	// The dashboard's page and data, as a browser gets them. Events come from what PreviewLog
	// prints, which AppOutputTests capture.
	[Collection("Console")]
	public class DashboardTests : IDisposable
	{
		readonly List<bool> _metrics = new List<bool>();
		readonly Dashboard _dashboard;
		readonly HttpClient _http = new HttpClient();

		public DashboardTests()
		{
			_dashboard = new Dashboard(0, on => { lock (_metrics) _metrics.Add(on); return 1; });
		}

		public void Dispose()
		{
			_dashboard.Dispose();
			_http.Dispose();
		}

		string Get(string path) => _http.GetStringAsync(_dashboard.Url + path).Result;

		[Fact]
		public void ThePageIsServed()
		{
			Assert.Contains("fuse-preview dashboard", Get(""));
			Assert.Equal(System.Net.HttpStatusCode.NotFound, _http.GetAsync(_dashboard.Url + "nope").Result.StatusCode);
		}

		[Fact]
		public void AskingForDataTurnsTheMetricsOn()
		{
			Assert.Empty(_metrics);
			Get("data");
			Get("data");
			Assert.Equal(new[] { true }, _metrics);
		}

		[Fact]
		public void EachAppHasItsSamples()
		{
			var phone = new object();
			var tablet = new object();
			_dashboard.Add(phone, new AppMetrics("Phone", 120.5, 59.9, 18.2, 0, 42));
			_dashboard.Add(tablet, new AppMetrics("Tablet", -1, 30, 40, 3, 7));
			_dashboard.Add(phone, new AppMetrics("Phone", 121, 60, 16.7, 0, 43));
			_dashboard.Disconnected(tablet);

			var data = JsonNode.Parse(Get("data?since=-1&log=0"));
			var apps = data["apps"].AsArray();
			Assert.Equal(new[] { "Phone", "Tablet" }, apps.Select(a => (string)a["device"]));
			Assert.Equal(2, apps[0]["samples"].AsArray().Count);
			Assert.Equal(121, (double)apps[0]["samples"][1][1]);
			Assert.Equal(43, (double)apps[0]["samples"][1][5]);
			Assert.False((bool)apps[1]["connected"]);

			var kinds = data["events"].AsArray().Select(e => (string)e[2]).ToList();
			Assert.Contains("Phone connected", kinds);
			Assert.Contains("Tablet disconnected", kinds);

			// Only what came after since.
			var later = JsonNode.Parse(Get("data?since=" + ((double)data["now"]).ToString(System.Globalization.CultureInfo.InvariantCulture)));
			Assert.All(later["apps"].AsArray(), a => Assert.Empty(a["samples"].AsArray()));
		}

		[Fact]
		public void ReloadsRebuildsAndErrorsAreMarked()
		{
			PreviewLog.Info("Preview updated");
			PreviewLog.Info("Rebuilding the app");
			PreviewLog.Error("App: Error: undefined is not a function");
			PreviewLog.Info("App: just a console.log");

			var events = JsonNode.Parse(Get("data"))["events"].AsArray().Select(e => ((string)e[1], (string)e[2])).ToList();
			Assert.Contains(("reload", "Preview updated"), events);
			Assert.Contains(("rebuild", "Rebuilding the app"), events);
			Assert.Contains(("error", "App: Error: undefined is not a function"), events);
			Assert.DoesNotContain(events, e => e.Item2 == "App: just a console.log");

			var log = JsonNode.Parse(Get("data"))["log"]["lines"].AsArray().Select(l => (string)l);
			Assert.Contains("App: just a console.log", log);
		}
	}
}
