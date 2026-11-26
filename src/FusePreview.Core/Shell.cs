using System;
using System.Collections.Generic;
using System.IO;
using System.Reactive;
using System.Security;

namespace Outracks.IO
{
	public interface IOldShell : IFileSystem
	{
	}

	public interface IFilePermission
	{
	}

	public class Shell : IShell
	{
		readonly IOldShell _shellImpl;
		readonly IFilePermission _filePermissionImpl;

		public Shell()
		{
			_shellImpl = new BclShell();
			_filePermissionImpl = new BclFilePermission();
		}

		/// <exception cref="InvalidPath" />
		/// <exception cref="SecurityException" />
		public IAbsolutePath ResolveAbsolutePath(string nativePath)
		{
			return _shellImpl.ResolveAbsolutePath(nativePath);
		}

		/// <exception cref="IOException"><paramref name="path"/> is a file name.-or-A network error has occurred. </exception>
		/// <exception cref="UnauthorizedAccessException">The caller does not have the required permission. </exception>
		/// <exception cref="PathTooLongException"/>
		/// <exception cref="DirectoryNotFoundException">The specified path is invalid (for example, it is on an unmapped drive). </exception>
		public IEnumerable<AbsoluteFilePath> GetFiles(AbsoluteDirectoryPath path)
		{
			return _shellImpl.GetFiles(path);
		}

		public IEnumerable<AbsoluteDirectoryPath> GetDirectories(AbsoluteDirectoryPath path)
		{
			return _shellImpl.GetDirectories(path);
		}

		public IEnumerable<AbsoluteFilePath> GetFiles(AbsoluteDirectoryPath path, string searchPattern)
		{
			return _shellImpl.GetFiles(path, searchPattern);
		}

		public IEnumerable<AbsoluteDirectoryPath> GetDirectories(AbsoluteDirectoryPath path, string searchPattern)
		{
			return _shellImpl.GetDirectories(path, searchPattern);
		}

		public Stream OpenRead(AbsoluteFilePath path)
		{
			return _shellImpl.OpenRead(path);
		}

		public Stream OpenWrite(AbsoluteFilePath path)
		{
			return _shellImpl.OpenWrite(path);
		}

		public void Delete(IAbsolutePath path)
		{
			_shellImpl.Delete(path);
		}

		public bool Exists(IAbsolutePath path)
		{
			return _shellImpl.Exists(path);
		}

		public void Copy(AbsoluteFilePath source, AbsoluteFilePath destination)
		{
			_shellImpl.Copy(source, destination);
		}

		public void Move(AbsoluteFilePath source, AbsoluteFilePath destination)
		{
			_shellImpl.Move(source, destination);
		}

		public void Move(AbsoluteDirectoryPath source, AbsoluteDirectoryPath destination)
		{
			_shellImpl.Move(source, destination);
		}

		public void Create(AbsoluteDirectoryPath directory)
		{
			_shellImpl.Create(directory);
		}

		public Stream Create(AbsoluteFilePath file)
		{
			return _shellImpl.Create(file);
		}

		public Stream CreateNew(AbsoluteFilePath file)
		{
			return _shellImpl.CreateNew(file);
		}

		public IObservable<Unit> Watch(AbsoluteFilePath file)
		{
			return _shellImpl.Watch(file);
		}

		public IObservable<FileSystemEventData> Watch(AbsoluteDirectoryPath path, Optional<string> filter = default(Optional<string>))
		{
			return _shellImpl.Watch(path, filter);
		}
	}
}
