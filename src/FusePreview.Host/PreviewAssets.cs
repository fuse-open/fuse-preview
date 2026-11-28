using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Outracks.Simulator;
using Outracks.Simulator.Bytecode;
using Outracks.Simulator.CodeGeneration;
using Outracks.Simulator.Protocol;
using Uno.Build.FuseJS;
using Uno.Configuration;
using Uno.Logging;
using Uno.ProjectFormat;

namespace Fuse.Preview
{
	// The files a preview reads at run time, sent to one client: files UX refers to
	// (Image File="..." and the like) go to its FileCache, bundle and FuseJS files to its
	// bundle. Each file is only sent again once its contents change.
	public class PreviewAssets : IDisposable
	{
		readonly string _projectPath;
		readonly Action<string> _log;
		readonly Dictionary<string, string> _sent = new Dictionary<string, string>();
		ImmutableList<ProjectDependency> _dependencies = ImmutableList<ProjectDependency>.Empty;
		readonly ScriptTranspiler _transpiler = new ScriptTranspiler();

		// bundleBaseline is the bundle the app was built with; only later edits are sent.
		// Resending an unchanged file is not harmless: an updated BundleFile loses its
		// BundlePath, which native image views on Android load from.
		public PreviewAssets(string projectPath, IReadOnlyDictionary<string, string> bundleBaseline, Action<string> log)
		{
			_projectPath = projectPath;
			_log = log;

			foreach (var entry in bundleBaseline)
				_sent[entry.Key] = entry.Value;
		}

		// Taken when a build starts, as the build copies the bundle into the app.
		public static IReadOnlyDictionary<string, string> SnapshotBundle(string projectPath, Action<string> log)
		{
			var assets = new PreviewAssets(projectPath, new Dictionary<string, string>(), log);
			foreach (var file in assets.ProjectBundleFiles())
			{
				var data = assets.TryRead(file.Path);
				if (data != null)
					assets._sent["bundle:" + file.Descriptor] = Hash(data);
			}
			return assets._sent;
		}

		// Sent ahead of the bytecode, which reads these files as soon as it runs. Bundle edits
		// made since the build go too.
		public IEnumerable<BytecodeUpdated> ForBytecode(ProjectBytecode bytecode)
		{
			_dependencies = bytecode.Dependencies;
			return Dependencies().Concat(Bundle());
		}

		public IEnumerable<BytecodeUpdated> Changed()
		{
			return Dependencies().Concat(Bundle());
		}

		// The UX's files, e.g. <JavaScript File="Main.ts" />. Those the build transpiles (FuseJS)
		// are transpiled here too, or the app would get them as written.
		IEnumerable<BytecodeUpdated> Dependencies()
		{
			HashSet<string> fuseJS = null;
			foreach (var dependency in _dependencies)
			{
				var data = TryRead(dependency.Path);
				if (data == null || !MarkSent("dependency:" + dependency.Descriptor, data))
					continue;

				fuseJS ??= new HashSet<string>(ProjectBundleFiles().Where(f => f.IsFuseJS).Select(f => System.IO.Path.GetFullPath(f.Path)));
				if (fuseJS.Contains(System.IO.Path.GetFullPath(dependency.Path)))
				{
					data = Transpile(dependency.Path, data);
					if (data == null)
					{
						// Retry on the next save.
						_sent.Remove("dependency:" + dependency.Descriptor);
						continue;
					}
				}

				yield return Execute(ImportExpression.UpdateFile(dependency.Descriptor, data));
			}
		}

		IEnumerable<BytecodeUpdated> Bundle()
		{
			foreach (var file in ProjectBundleFiles())
			{
				var data = TryRead(file.Path);
				if (data == null || !MarkSent("bundle:" + file.Descriptor, data))
					continue;

				if (file.IsFuseJS)
				{
					data = Transpile(file.Path, data);
					if (data == null)
					{
						// Retry on the next save.
						_sent.Remove("bundle:" + file.Descriptor);
						continue;
					}
				}

				_log("Sending " + file.Descriptor);
				yield return Execute(BundleFiles.AddOrUpdateFile(file.Descriptor, data));
			}
		}

		struct BundleFile
		{
			public string Path;
			public string Descriptor;
			public bool IsFuseJS;
		}

		IEnumerable<BundleFile> ProjectBundleFiles()
		{
			Project project;
			try
			{
				project = Project.Load(_projectPath);
			}
			catch (Exception e)
			{
				_log("Failed to load " + _projectPath + ": " + e.Message);
				yield break;
			}

			var files = project.BundleFiles.Select(f => new { f.NativePath, f.UnixPath, IsFuseJS = false })
				.Concat(project.FuseJSFiles.Select(f => new { f.NativePath, f.UnixPath, IsFuseJS = true }));

			foreach (var file in files)
				yield return new BundleFile
				{
					Path = System.IO.Path.Combine(project.RootDirectory, file.NativePath),
					Descriptor = file.UnixPath.Replace('\\', '/'),
					IsFuseJS = file.IsFuseJS,
				};
		}

		byte[] Transpile(string path, byte[] data)
		{
			string output, error;
			if (_transpiler.TryTranspile(path, Encoding.UTF8.GetString(data), out output, out error))
				return Encoding.UTF8.GetBytes(output);

			_log("Failed to transpile " + path + ": " + error);
			return null;
		}

		bool MarkSent(string key, byte[] data)
		{
			var hash = Hash(data);
			string previous;
			if (_sent.TryGetValue(key, out previous) && previous == hash)
				return false;

			_sent[key] = hash;
			return true;
		}

		byte[] TryRead(string path)
		{
			try
			{
				return File.ReadAllBytes(path);
			}
			catch (Exception e)
			{
				_log("Failed to read " + path + ": " + e.Message);
				return null;
			}
		}

		static string Hash(byte[] data)
		{
			using (var sha = SHA1.Create())
				return Convert.ToBase64String(sha.ComputeHash(data));
		}

		static BytecodeUpdated Execute(Statement statement)
		{
			return new BytecodeUpdated(new Lambda(Signature.Action(), Enumerable.Empty<BindVariable>(), new[] { statement }));
		}

		public void Dispose()
		{
			lock (this)
			{
				try
				{
					_transpiler.Dispose();
				}
				catch (Exception e)
				{
					_log("Failed to stop the transpiler: " + e.Message);
				}
			}
		}
	}
}
