using System.Runtime.CompilerServices;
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
		// Records what the dashboard asks; apps answer with what they were asked.
		sealed class Host : IDashboardHost
		{
			public readonly List<bool> Metrics = new List<bool>();
			public readonly List<string> Calls = new List<string>();
			public bool DesignMode { get; set; }

			public int SetMetrics(bool on)
			{
				lock (Metrics)
					Metrics.Add(on);
				return 1;
			}

			public (bool Succeeded, string Text) Ask(object app, string kind, string argument) =>
				app == null ? (false, "No app is connected to this preview.") :
				argument == "gone"
					? (false, "There is no element at gone")
					: (true, new JsonObject { ["app"] = app.ToString(), ["kind"] = kind, ["argument"] = argument }.ToJsonString());

			public int SetDesignMode(bool on)
			{
				DesignMode = on;
				lock (Calls)
					Calls.Add("design " + on);
				return 1;
			}

			public void Highlight(string file, int line)
			{
				lock (Calls)
					Calls.Add("highlight " + file + ":" + line);
			}

			public void Reveal(string file, int line)
			{
				lock (Calls)
					Calls.Add("reveal " + file + ":" + line);
			}

			public void Outline(object app, string path, string file, int line)
			{
				lock (Calls)
					Calls.Add("outline " + app + " " + path + " " + file + ":" + line);
			}

			public string SetAttributes(string file, int line, string tag, IReadOnlyList<(string Name, string Value)> changes)
			{
				lock (Calls)
					Calls.Add("save " + file + ":" + line + " " + string.Join(", ", changes.Select(c => c.Name + "=" + (c.Value ?? "(removed)"))));
				return file == "Bound.ux" ? "Value is set by a binding." : null;
			}
		}

		sealed class Session
		{
			readonly string _name;
			public Session(string name) { _name = name; }
			public override string ToString() => _name;
		}

		readonly Host _host = new Host();
		readonly Dashboard _dashboard;
		readonly HttpClient _http = new HttpClient();
		List<bool> _metrics => _host.Metrics;

		public DashboardTests()
		{
			_dashboard = new Dashboard(0, _host);
		}

		HttpResponseMessage Post(string path, bool fromDashboard = true)
		{
			var request = new HttpRequestMessage(HttpMethod.Post, _dashboard.Url + path);
			if (fromDashboard)
				request.Headers.Add("X-Fuse-Preview", "1");
			return _http.SendAsync(request).Result;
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
		public void ChangesAreSavedToTheElementsFile()
		{
			var changes = Uri.EscapeDataString("[[\"Margin\",\"8, 0, 8, 0\"],[\"Width\",null]]");
			var saved = Post("save?file=" + Uri.EscapeDataString("Pages/Home.ux") + "&line=12&changes=" + changes);
			Assert.Equal("{}", saved.Content.ReadAsStringAsync().Result);
			Assert.Contains("save Pages/Home.ux:12 Margin=8, 0, 8, 0, Width=(removed)", _host.Calls);

			var bound = Post("save?file=Bound.ux&line=3&changes=" + Uri.EscapeDataString("[[\"Value\",\"x\"]]"));
			Assert.Contains("binding", bound.Content.ReadAsStringAsync().Result);
			Assert.Equal(System.Net.HttpStatusCode.BadRequest, Post("save?file=a.ux&line=1&changes=nope").StatusCode);
			Assert.Equal(System.Net.HttpStatusCode.Forbidden, Post("save?file=a.ux&line=1&changes=[]", fromDashboard: false).StatusCode);
		}

		[Fact]
		public void ThePageLinksOnlyFilesThatAreServed()
		{
			var page = Get("");
			var links = System.Text.RegularExpressions.Regex.Matches(page, "(?:href|src)=\"([^\"]+)\"").Select(m => m.Groups[1].Value).Where(l => !l.StartsWith("data:")).ToList();
			Assert.Contains("js/main.js", links);
			foreach (var link in links)
			{
				var response = _http.GetAsync(_dashboard.Url + link).Result;
				Assert.True(response.IsSuccessStatusCode, link);
				Assert.Equal(link.EndsWith(".js") ? "text/javascript" : "text/css", response.Content.Headers.ContentType.MediaType);
			}
			// The modules main.js imports, and those they import, are served too.
			var modules = new Queue<string>(new[] { "js/main.js" });
			var seen = new HashSet<string>();
			while (modules.Count > 0)
			{
				var module = modules.Dequeue();
				if (!seen.Add(module))
					continue;
				foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(Get(module), "from \"\\./([\\w.]+)\""))
					modules.Enqueue("js/" + m.Groups[1].Value);
			}
			Assert.True(seen.Count >= 9, string.Join(", ", seen));
		}

		[Fact]
		public void TheDataNamesTheApp()
		{
			using var named = new Dashboard(0, _host, "Sticky Headers");
			Assert.Contains("\"title\":\"Sticky Headers\"", _http.GetStringAsync(named.Url + "data").Result);
		}

		[Fact]
		public void AskingForDataTurnsTheMetricsOn()
		{
			Assert.Empty(_metrics);
			Get("data");
			Get("data");
			Assert.Equal(new[] { true }, _metrics);
		}

		[MethodImpl(MethodImplOptions.NoInlining)]
		WeakReference ConnectAndDisconnect(int count)
		{
			WeakReference first = null;
			for (var i = 0; i < count; i++)
			{
				var session = new Session("app " + i);
				first = first ?? new WeakReference(session);
				_dashboard.Add(session, new AppMetrics("Device " + i, 100, 60, 16, 0, 10));
				_dashboard.Disconnected(session);
			}
			return first;
		}

		[Fact]
		public void DisconnectedAppsAreKeptFewAndDoNotKeepTheirSessions()
		{
			var first = ConnectAndDisconnect(50);
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();

			Assert.False(first.IsAlive);
			var apps = JsonNode.Parse(Get("data?since=-1&log=0"))["apps"].AsArray();
			Assert.Equal(8, apps.Count);
			Assert.Equal("Device 49", (string)apps[7]["device"]);
		}

		[Fact]
		public void EachAppHasItsSamples()
		{
			var phone = new Session("phone");
			var tablet = new Session("tablet");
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
		public void TheElementsViewAsksTheAppItShows()
		{
			// Before any app is known, the preview's first one is asked.
			Assert.Equal("No app is connected to this preview.", (string)JsonNode.Parse(Get("tree"))["error"]);

			var phone = new Session("phone");
			var tablet = new Session("tablet");
			_dashboard.Add(phone, new AppMetrics("Phone", 1, 60, 16, 0, 1));
			_dashboard.Add(tablet, new AppMetrics("Tablet", 1, 60, 16, 0, 1));

			var tree = JsonNode.Parse(Get("tree?app=2"));
			Assert.Equal(("tablet", AppQuery.Tree), ((string)tree["app"], (string)tree["kind"]));
			var inspected = JsonNode.Parse(Get("inspect?app=1&target=" + Uri.EscapeDataString("1/0/2")));
			Assert.Equal(("phone", AppQuery.Inspect, "1/0/2"), ((string)inspected["app"], (string)inspected["kind"], (string)inspected["argument"]));

			// No app named: the first; an app that cannot answer: why.
			Assert.Equal("phone", (string)JsonNode.Parse(Get("tree"))["app"]);
			Assert.Equal("There is no element at gone", (string)JsonNode.Parse(Get("inspect?app=1&target=gone"))["error"]);
		}

		[Fact]
		public void ATapInDesignModeIsSelected()
		{
			Assert.Null(JsonNode.Parse(Get("data"))["selected"]);
			var phone = new Session("phone");
			_dashboard.Add(phone, new AppMetrics("Phone", 1, 60, 16, 0, 1));
			_dashboard.Selected(phone, "Pages/Home.ux", 12, "1/4");

			var selected = JsonNode.Parse(Get("data"))["selected"];
			Assert.Equal((1, 1, "Pages/Home.ux", 12, "1/4"), ((int)selected["n"], (int)selected["app"], (string)selected["file"], (int)selected["line"], (string)selected["path"]));
		}

		[Fact]
		public void TheDashboardHighlightsRevealsAndTurnsDesignMode()
		{
			Assert.Equal(System.Net.HttpStatusCode.NoContent, Post("highlight?file=" + Uri.EscapeDataString("Pages/Home.ux") + "&line=12").StatusCode);
			Post("reveal?file=MainView.ux&line=3");
			Post("design?on=true");
			// An element selected in the tree is outlined alone, by its path, in its app.
			Post("highlight?app=0&path=" + Uri.EscapeDataString("5/2/0") + "&file=" + Uri.EscapeDataString("Pages/Home.ux") + "&line=9");
			Assert.Equal(new[] { "highlight Pages/Home.ux:12", "reveal MainView.ux:3", "design True", "outline  5/2/0 Pages/Home.ux:9" }, _host.Calls);
			Assert.True((bool)JsonNode.Parse(Get("data"))["design"]);
		}

		[Fact]
		public void ChangesComeFromTheDashboardOnly()
		{
			// A form or page elsewhere cannot add the header.
			Assert.Equal(System.Net.HttpStatusCode.Forbidden, Post("design?on=true", fromDashboard: false).StatusCode);

			// A page whose name was pointed here sends its own name.
			var rebound = new HttpRequestMessage(HttpMethod.Get, _dashboard.Url + "data");
			rebound.Headers.Host = "evil.example:" + new Uri(_dashboard.Url).Port;
			Assert.Equal((System.Net.HttpStatusCode)421, _http.SendAsync(rebound).Result.StatusCode);
			Assert.Empty(_host.Calls);
		}

		[Fact]
		public void ARequestsStartAndEndAreOneRequest()
		{
			var phone = new Session("phone");
			_dashboard.Report(phone, new AppNetwork("{\"id\":\"a-1\",\"method\":\"GET\",\"url\":\"https://example.com/a\",\"started\":1000}"));
			_dashboard.Report(phone, new AppNetwork("{\"id\":\"a-2\",\"method\":\"POST\",\"url\":\"https://example.com/b\",\"started\":1001}"));
			_dashboard.Report(phone, new AppNetwork("{\"id\":\"a-1\",\"status\":200,\"duration\":52,\"responseBody\":\"{}\"}"));
			_dashboard.Report(phone, new AppNetwork("not json"));

			var all = JsonNode.Parse(Get("network"));
			var requests = all["requests"].AsArray();
			Assert.Equal(new[] { "a-1", "a-2" }, requests.Select(r => (string)r["id"]));
			Assert.Equal(("GET", 200, 52), ((string)requests[0]["method"], (int)requests[0]["status"], (int)requests[0]["duration"]));
			Assert.Null(requests[1]["status"]);
			Assert.Equal(1, (int)requests[0]["app"]);

			// Only what changed since, until the requests are cleared.
			var change = (int)all["change"];
			var cleared = (int)all["cleared"];
			_dashboard.Report(phone, new AppNetwork("{\"id\":\"a-2\",\"status\":0,\"failed\":true}"));
			var later = JsonNode.Parse(Get($"network?since={change}&cleared={cleared}"))["requests"].AsArray();
			Assert.Equal("a-2", (string)Assert.Single(later)["id"]);
			Assert.True((bool)later[0]["failed"]);

			Post("network/clear");
			var afterClear = JsonNode.Parse(Get($"network?since={change}&cleared={cleared}"));
			Assert.Empty(afterClear["requests"].AsArray());
			Assert.NotEqual(cleared, (int)afterClear["cleared"]);
		}

		[Fact]
		public void AgentsGetTheRequestsBrieflyThenOneInFull()
		{
			var phone = new Session("phone");
			_dashboard.Report(phone, new AppNetwork("{\"id\":\"a-1\",\"method\":\"GET\",\"url\":\"https://example.com/a\",\"requestHeaders\":[\"Accept\",\"*/*\"]}"));
			_dashboard.Report(phone, new AppNetwork("{\"id\":\"a-1\",\"status\":200,\"duration\":52,\"responseBody\":\"{}\"}"));

			var brief = JsonNode.Parse(_dashboard.Network("since=0"));
			var request = Assert.Single(brief["requests"].AsArray());
			Assert.Equal(("a-1", 200, 52), ((string)request["id"], (int)request["status"], (int)request["duration"]));
			Assert.Null(request["requestHeaders"]);
			Assert.Null(request["responseBody"]);
			Assert.Empty(JsonNode.Parse(_dashboard.Network("since=" + brief["change"]))["requests"].AsArray());

			var full = JsonNode.Parse(_dashboard.Network("id=1/a-1"));
			Assert.Equal("{}", (string)full["responseBody"]);
			Assert.Contains("No request 1/a-9", (string)JsonNode.Parse(_dashboard.Network("id=1/a-9"))["error"]);
			// Asking turns the apps' reporting on, as the page does.
			Assert.Equal(new[] { true }, _metrics);
		}

		[Fact]
		public void TheNetworkTabSaysWhatTheLibrariesCannotReport()
		{
			Assert.Empty(JsonNode.Parse(Get("network"))["missing"].AsArray());

			using var older = new Dashboard(0, _host, null, new[] { "FUSE_PREVIEW_HTTP" });
			var missing = JsonNode.Parse(_http.GetStringAsync(older.Url + "network").Result)["missing"].AsArray();
			Assert.Equal("WebSockets", (string)Assert.Single(missing)["shows"]);
		}

		[Fact]
		public void AnAppWithoutADeviceNameConnectsOnce()
		{
			var app = new Session("app");
			_dashboard.Add(app, new AppMetrics("", 100, 60, 16, 0, 10));
			_dashboard.Add(app, new AppMetrics("", 101, 60, 16, 0, 10));
			var events = JsonNode.Parse(Get("data"))["events"].AsArray();
			Assert.Single(events, e => (string)e[1] == "connect");
		}

		[Fact]
		public void AWebSocketsMessagesAddUp()
		{
			var phone = new Session("phone");
			_dashboard.Report(phone, new AppNetwork("{\"id\":\"ws-1\",\"kind\":\"websocket\",\"url\":\"ws://example.com/\",\"started\":1000}"));
			_dashboard.Report(phone, new AppNetwork("{\"id\":\"ws-1\",\"status\":101}"));
			for (var i = 0; i < 205; i++)
				_dashboard.Report(phone, new AppNetwork("{\"id\":\"ws-1\",\"message\":{\"t\":" + i + ",\"out\":" + (i % 2 == 0 ? "true" : "false") + ",\"size\":3,\"text\":\"m" + i + "\"}}"));

			var socket = Assert.Single(JsonNode.Parse(Get("network"))["requests"].AsArray());
			Assert.Equal((205, 615L, 101), ((int)socket["messages"], (long)socket["size"], (int)socket["status"]));
			Assert.Null(socket["message"]);
			// The latest ones are kept.
			var list = socket["messageList"].AsArray();
			Assert.Equal(200, list.Count);
			Assert.Equal(("m5", "m204"), ((string)list[0]["text"], (string)list[199]["text"]));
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
