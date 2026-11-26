using System;
using System.IO;
using Fuse.Preview;
using FusePreview.Cli;
using Xunit;

namespace FusePreview.Tests
{
	static class TempDir
	{
		public static string Create()
		{
			// The real path: macOS reports /private/var/... for /var/...
			var dir = Path.Combine(Path.GetTempPath(), "fuse-preview-tests-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(dir);
			return new DirectoryInfo(dir).FullName;
		}
	}

	public class ProjectLocatorTests : IDisposable
	{
		readonly string _dir = TempDir.Create();

		public void Dispose() => Directory.Delete(_dir, true);

		string Touch(params string[] path)
		{
			var file = Path.Combine(_dir, Path.Combine(path));
			Directory.CreateDirectory(Path.GetDirectoryName(file));
			File.WriteAllText(file, "{}");
			return file;
		}

		[Fact]
		public void FindsTheProjectInAParentDirectory()
		{
			var project = Touch("app", "App.unoproj");
			var deep = Path.Combine(_dir, "app", "Assets", "Images");
			Directory.CreateDirectory(deep);

			Assert.Equal(project, ProjectLocator.Find(null, deep, out var error));
			Assert.Null(error);
		}

		[Fact]
		public void AcceptsAFileOrItsDirectory()
		{
			var project = Touch("app", "App.unoproj");
			Assert.Equal(project, ProjectLocator.Find(project, _dir, out _));
			Assert.Equal(project, ProjectLocator.Find("app", _dir, out _));
		}

		[Fact]
		public void RejectsADirectoryWithTwoProjects()
		{
			Touch("app", "A.unoproj");
			Touch("app", "B.unoproj");

			Assert.Null(ProjectLocator.Find("app", _dir, out var error));
			Assert.Contains("More than one .unoproj", error);
			Assert.Contains("A.unoproj", error);
		}

		[Fact]
		public void ReportsAMissingPath()
		{
			Assert.Null(ProjectLocator.Find("nope", _dir, out var error));
			Assert.Contains("does not exist", error);
		}
	}

	public class UnoVersionCheckTests : IDisposable
	{
		readonly string _dir = TempDir.Create();

		public void Dispose() => Directory.Delete(_dir, true);

		[Fact]
		public void ReadsTheVersionOfTheAppsUnoPackage()
		{
			var uno = Path.Combine(_dir, "node_modules", "@fuse-open", "uno");
			Directory.CreateDirectory(uno);
			File.WriteAllText(Path.Combine(uno, "package.json"),
				"{ \"name\": \"@fuse-open/uno\", \"version\": \"9.9.9-test\" }");

			Assert.Equal("9.9.9-test", UnoVersionCheck.AppUnoVersion(_dir));
		}

		[Fact]
		public void CompilerVersionIsKnown()
		{
			Assert.False(string.IsNullOrEmpty(UnoVersionCheck.CompilerVersion));
		}
	}
}
