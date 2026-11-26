using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using Outracks.IO;
using Uno;

namespace Outracks
{
	// Host replacement for Studio's ShellOSX (which is AppKit-based).
	public class BclShell : IOldShell
	{

		public IAbsolutePath ResolveAbsolutePath(string nativePath) => AbsoluteFilePath.Parse(nativePath);

		public IEnumerable<AbsoluteFilePath> GetFiles(AbsoluteDirectoryPath path) =>
			Directory.GetFiles(path.NativePath).Select(AbsoluteFilePath.Parse);

		public IEnumerable<AbsoluteFilePath> GetFiles(AbsoluteDirectoryPath path, string pattern) =>
			Directory.GetFiles(path.NativePath, pattern).Select(AbsoluteFilePath.Parse);

		public IEnumerable<AbsoluteDirectoryPath> GetDirectories(AbsoluteDirectoryPath path) =>
			Directory.GetDirectories(path.NativePath).Select(AbsoluteDirectoryPath.Parse);

		public IEnumerable<AbsoluteDirectoryPath> GetDirectories(AbsoluteDirectoryPath path, string pattern) =>
			Directory.GetDirectories(path.NativePath, pattern).Select(AbsoluteDirectoryPath.Parse);

		public bool Exists(IAbsolutePath path) => File.Exists(path.NativePath) || Directory.Exists(path.NativePath);

		public Stream OpenRead(AbsoluteFilePath path) => File.OpenRead(path.NativePath);
		public Stream OpenWrite(AbsoluteFilePath path) => File.OpenWrite(path.NativePath);
		public void Delete(IAbsolutePath path) => File.Delete(path.NativePath);

		public void Copy(AbsoluteFilePath source, AbsoluteFilePath destination) =>
			File.Copy(source.NativePath, destination.NativePath, true);

		public void Move(AbsoluteFilePath source, AbsoluteFilePath destination) =>
			File.Move(source.NativePath, destination.NativePath);

		public void Move(AbsoluteDirectoryPath source, AbsoluteDirectoryPath destination) =>
			Directory.Move(source.NativePath, destination.NativePath);

		public void Create(AbsoluteDirectoryPath directory) => Directory.CreateDirectory(directory.NativePath);
		public Stream Create(AbsoluteFilePath file) => File.Create(file.NativePath);
		public Stream CreateNew(AbsoluteFilePath file) => File.Create(file.NativePath);

		public IObservable<Unit> Watch(AbsoluteFilePath file) => Observable.Never<Unit>();

		public IObservable<FileSystemEventData> Watch(AbsoluteDirectoryPath path, Optional<string> filter = default(Optional<string>)) =>
			Observable.Never<FileSystemEventData>();
	}

	public class BclFilePermission : IFilePermission
	{
	}
}
