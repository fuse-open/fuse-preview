using System;
using System.IO;
using System.Linq;
using System.Threading;
using Outracks.Simulator;
using Outracks.Simulator.Protocol;
using Uno.Logging;

namespace Fuse.Preview
{
	// Public entry point for the CLI: build a preview app in-process.
	public static class PreviewRunner
	{
		public static bool Build(string projectPath, string unoVersion, bool verbose, string target = "dotnet")
		{
			if (target.StartsWith("android"))
				EnsureAndroidEnvironment();

			var log = new Log(Console.Out, Console.Error);
			var builder = new UnoBuild(unoVersion, TargetFor(target));

			var result = builder.TryBuild(
				new BuildProject(projectPath, ImmutableList<string>.Empty, false, verbose),
				log);

			if (!result.HasValue)
			{
				// The android backend builds the APK and then unwinds with
				// CilBackendEarlyOut, so a produced artifact still means success.
				var artifact = FindArtifact(projectPath, target);
				if (artifact != null)
				{
					Console.WriteLine("Preview build: " + artifact);
					return true;
				}

				Console.Error.WriteLine("Preview build failed.");
				return false;
			}

			Console.WriteLine("Preview build: " + result.Value.Assembly);
			return true;
		}

		// The toolchain resolves these from the config first, then the environment.
		// An in-process build has no shell environment to inherit, so mirror the
		// same order here and log what was used.
		static void EnsureAndroidEnvironment()
		{
			var config = Uno.Configuration.UnoConfig.Current;

			var sdk = config.GetFullPathArray("android.sdk", "android.sdk.directory").FirstOrDefault();
			var jdk = config.GetFullPathArray("java.jdk", "java.jdk.directory").FirstOrDefault();

			if (string.IsNullOrEmpty(sdk))
				sdk = Environment.GetEnvironmentVariable("ANDROID_SDK")
					?? Environment.GetEnvironmentVariable("ANDROID_HOME");

			if (string.IsNullOrEmpty(sdk))
				sdk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
					"Library", "Android", "sdk");

			if (string.IsNullOrEmpty(jdk))
				jdk = Environment.GetEnvironmentVariable("JAVA_HOME");

			if (string.IsNullOrEmpty(jdk))
				jdk = "/Applications/Android Studio.app/Contents/jbr/Contents/Home";

			if (Directory.Exists(sdk))
				Environment.SetEnvironmentVariable("ANDROID_SDK", sdk);
			else
				sdk = "(not found)";

			if (Directory.Exists(jdk))
				Environment.SetEnvironmentVariable("JAVA_HOME", jdk);
			else
				jdk = "(not found)";

			if (Environment.GetEnvironmentVariable("FUSE_PREVIEW_DEBUG") == "1")
				Console.Error.WriteLine("android sdk=" + sdk + " jdk=" + jdk);
		}

		static string FindArtifact(string projectPath, string target)
		{
			var root = Path.Combine(Path.GetDirectoryName(projectPath), "build", "preview", "previewhost");
			if (!Directory.Exists(root))
				return null;

			var pattern = target.StartsWith("android") ? "*.apk" : "*.dll";
			var found = Directory.GetFiles(root, pattern, SearchOption.AllDirectories);
			return found.Length == 0
				? null
				: found.OrderByDescending(f => new FileInfo(f).Length).First();
		}

		static Uno.Build.BuildTarget TargetFor(string target)
		{
			switch (target)
			{
				case "android": return PreviewTarget.Android;
				case "android-emu": return PreviewTarget.AndroidEmu;
				default: return PreviewTarget.DotNet;
			}
		}

		// Starts the proxy the preview app connects to, registers this project with
		// it, and waits for Ctrl+C.
		public static void StartHost(int port, string projectPath, string[] defines)
		{
			using (var proxy = ProxyServer.Start(msg => Console.WriteLine(msg)))
			using (var server = new SimulatorServer(port + 1, projectPath, "dev", msg => Console.WriteLine(msg)))
			{
				proxy.AddProject(port + 1, "", projectPath, defines);
				Console.WriteLine("Proxy listening on port " + port + ", host on " + (port + 1) + " (Ctrl+C to stop)");

				using (var stop = new ManualResetEventSlim())
				{
					Console.CancelKeyPress += (s, e) => { e.Cancel = true; stop.Set(); };
					stop.Wait();
				}
			}
		}
	}
}
