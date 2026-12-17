using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FusePreview.Cli;
using Xunit;

namespace FusePreview.Tests
{
	// Needs the Windows .NET app loader, preview packages and an interactive Windows
	// session with OpenGL. The window stays hidden throughout the test.
	public class DesktopIntegrationTests
	{
		sealed class DesktopFact : FactAttribute
		{
			public DesktopFact()
			{
				if (!OperatingSystem.IsWindows() || Environment.GetEnvironmentVariable("FUSE_PREVIEW_DESKTOP_TESTS") != "1")
					Skip = "Set FUSE_PREVIEW_DESKTOP_TESTS=1 on Windows to run the desktop preview.";
			}
		}

		readonly ConcurrentQueue<string> _log = new ConcurrentQueue<string>();
		readonly string _root = TempDir.Create();
		Process _mcp;
		int _id;

		[DesktopFact]
		public async Task ReloadsAndCleansUpARealHeadlessApp()
		{
			var project = Directory.CreateDirectory(Path.Combine(_root, "Test Project")).FullName;
			void Write(string file, string content) => File.WriteAllText(Path.Combine(project, file), content);

			const string code = "public class Probe : Fuse.Controls.Panel { }";
			const string js = "module.exports = {title: 'JS-A'};";
			const string ux = """
				<App>
					<JavaScript File="Probe.js" />
					<Probe>
						<Rectangle Color="#ff0000" Alignment="Top" Height="60"/>
						<Rectangle Color="#0000ff" Alignment="Bottom" Height="60"/>
						<StackPanel Alignment="Center">
							<Text Value="UX-A" ux:Name="version" />
							<Text Value="{title}" />
							<Button Text="Click" ux:Name="action">
								<Clicked><Set version.Value="Tapped" /></Clicked>
							</Button>
						</StackPanel>
					</Probe>
				</App>
				""";
			const string projectFile = """
				{ "RootNamespace": "", "Packages": ["Fuse", "FuseJS"],
				  "Includes": ["MainView.ux:UX", "Probe.uno:SourceFile", "Probe.js:Bundle"] }
				""";
			Write("Test.unoproj", projectFile);
			Write("MainView.ux", ux);
			Write("Probe.js", js);
			Write("Probe.uno", code);

			using var host = Start("desktop", project, "--headless", "--verbose", "--port", FreePort());
			host.OutputDataReceived += (_, e) => { if (e.Data != null) _log.Enqueue(e.Data); };
			host.BeginOutputReadLine();
			try
			{
				for (int i = 0; i < 600 && !host.HasExited && !_log.Any(l => l.Contains("Preview updated")); ++i)
					await Task.Delay(100);
				Assert.True(_log.Any(l => l.Contains("Preview updated")), string.Join("\n", _log.TakeLast(25)));
				using var first = LastApp();
				Assert.Equal(IntPtr.Zero, first.MainWindowHandle);
				var desktop = Path.Combine(project, "build", "preview", "desktop");
				var obj = Path.Combine(desktop, "obj");
				var scratch = Assert.Single(Directory.GetDirectories(obj, "session-*"));
				File.WriteAllText(Path.Combine(scratch, "movie.mp4"), "decoder scratch");
				var data = Directory.CreateDirectory(Path.Combine(desktop, "fs_data")).FullName;
				File.WriteAllText(Path.Combine(data, "saved"), "plan");
				using var mcp = _mcp = Start("mcp", project);
				try
				{
					await Call("wait", new { label = "JS-A" });
					Assert.Contains("JS-A", await Call("get_element_tree"));
					var png = Convert.FromBase64String(await Call("screenshot"));
					var rgba = ScreenshotMarks.Decode(png, out var w, out var h);
					Assert.NotNull(rgba);
					Assert.True(w > 20 && h > 120);
					Assert.Equal(new byte[] { 255, 0, 0, 255 }, rgba.AsSpan((10 * w + 10) * 4, 4).ToArray());
					Assert.Equal(new byte[] { 0, 0, 255, 255 }, rgba.AsSpan(((h - 10) * w + 10) * 4, 4).ToArray());
					var stats = JsonNode.Parse(await Call("get_stats"));
					Assert.True((double)stats["memory"] > 0);
					Assert.True((int)stats["frames"] > 0);

					Write("MainView.ux", ux.Replace("UX-A", "UX-B"));
					Assert.StartsWith("Reloaded", await Call("wait_for_reload"));
					Assert.Contains("UX-B", await Call("get_element_tree"));
					Write("Probe.js", js.Replace("JS-A", "JS-B"));
					Assert.StartsWith("Reloaded", await Call("wait_for_reload"));
					Assert.Contains("JS-B", await Call("get_element_tree"));

					// A broken edit must leave the previous app connected and interactive.
					Write("Probe.uno", code.Replace("{ }", "{ invalid }"));
					Assert.Contains("did not build", await Call("wait_for_reload", error: true));
					Assert.Contains("Probe.uno", await Call("get_problems"));
					Assert.False(first.HasExited);
					Assert.True(Directory.Exists(scratch));
					Assert.StartsWith("Tapped", await Call("tap", new { target = "#action" }));
					Assert.Contains("Tapped", await Call("get_element_tree"));

					Write("Probe.uno", code.Replace("{ }", "{ public int Value; }"));
					Assert.StartsWith("Reloaded", await Call("wait_for_reload"));
					await Call("wait", new { label = "JS-B" });
					Assert.StartsWith("No problems", await Call("get_problems"));
					Assert.Contains("UX-B", await Call("get_element_tree"));
					Assert.True(first.HasExited);
					Assert.False(Directory.Exists(scratch));
					Assert.Equal("plan", File.ReadAllText(Path.Combine(data, "saved")));
					using var second = LastApp();
					Assert.False(second.HasExited);

					Write("Test.unoproj", projectFile.Replace("\"RootNamespace\"", "\"Name\": \"Renamed\", \"RootNamespace\""));
					Assert.StartsWith("Reloaded", await Call("wait_for_reload"));
					await Call("wait", new { label = "JS-B" });
					Assert.True(second.HasExited);
					Assert.True(File.Exists(Path.Combine(desktop, "Renamed.exe.dll")));
					using var renamed = LastApp();
					Assert.False(renamed.HasExited);

					// Kill only the CLI, like an editor or terminal going away.
					host.Kill();
					await renamed.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
				}
				finally
				{
					mcp.StandardInput.Close();
					if (!mcp.HasExited)
						mcp.Kill(entireProcessTree: true);
					await mcp.WaitForExitAsync();
				}
			}
			finally
			{
				if (!host.HasExited)
					host.Kill(entireProcessTree: true);
				await host.WaitForExitAsync();
				// When an assertion fails, the host can exit before its job has released
				// the preview's mapped DLLs. Allow those handles to close before cleanup.
				for (int i = 0; ; ++i)
				{
					try { Directory.Delete(_root, true); break; }
					catch (Exception e) when (i < 40 && (e is IOException || e is UnauthorizedAccessException))
					{
						await Task.Delay(100);
					}
				}
			}
		}

		Process LastApp()
		{
			var match = _log.Select(l => Regex.Match(l, @"Desktop preview process (\d+)")).Last(m => m.Success);
			return Process.GetProcessById(int.Parse(match.Groups[1].Value));
		}

		Process Start(params string[] args)
		{
			var info = new ProcessStartInfo("dotnet")
			{
				RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
				CreateNoWindow = true, UseShellExecute = false,
			};
			info.ArgumentList.Add(typeof(McpServer).Assembly.Location);
			foreach (var arg in args)
				info.ArgumentList.Add(arg);
			var process = Process.Start(info);
			process.ErrorDataReceived += (_, e) => { if (e.Data != null) _log.Enqueue(e.Data); };
			process.BeginErrorReadLine();
			return process;
		}

		async Task<string> Call(string name, object arguments = null, bool error = false)
		{
			await _mcp.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new {
				jsonrpc = "2.0", id = ++_id, method = "tools/call", @params = new { name, arguments = arguments ?? new { } }
			}));
			var line = await _mcp.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(80));
			var reply = JsonNode.Parse(line);
			var result = reply["result"];
			if (result == null || (bool)result["isError"] != error)
				Assert.Fail(name + ": " + line[..Math.Min(line.Length, 512)] + "\n" +
					string.Join("\n", _log.TakeLast(40).Select(l => l[..Math.Min(l.Length, 250)])));
			var content = result["content"][0];
			return (string)(content["text"] ?? content["data"]);
		}

		static string FreePort()
		{
			// The proxy, preview host and dashboard use consecutive ports.
			for (int attempt = 0; ; ++attempt)
			{
				var port = Random.Shared.Next(15000, 48000);
				try
				{
					using var proxy = new TcpListener(IPAddress.Loopback, port);
					using var host = new TcpListener(IPAddress.Loopback, port + 1);
					using var dashboard = new TcpListener(IPAddress.Loopback, port + 2);
					proxy.Start();
					host.Start();
					dashboard.Start();
					return port.ToString();
				}
				catch (SocketException) when (attempt < 20) { }
			}
		}
	}
}
