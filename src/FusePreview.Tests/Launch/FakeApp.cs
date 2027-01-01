using System;
using System.IO;
using System.Threading;

namespace FusePreview.Tests
{
	// Runs in place of a preview app: a copy of this assembly, which dotnet starts at Main.
	static class FakeApp
	{
		// What it prints first, before its process id.
		public const string Greeting = "Fake app ";

		static void Main()
		{
			Console.WriteLine(Greeting + Environment.ProcessId);
			Thread.Sleep(Timeout.Infinite);
		}

		// Leaves the app in dir/obj, as a desktop build does.
		public static string Build(string dir)
		{
			var assembly = typeof(FakeApp).Assembly.Location;
			var app = Path.Combine(Directory.CreateDirectory(Path.Combine(dir, "obj")).FullName, "Fake.exe.dll");
			File.Copy(assembly, app);
			File.Copy(Path.ChangeExtension(assembly, ".runtimeconfig.json"), Path.ChangeExtension(app, ".runtimeconfig.json"));
			return app;
		}
	}
}
