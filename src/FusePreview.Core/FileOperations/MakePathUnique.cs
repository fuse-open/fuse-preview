using System;
using System.Globalization;
using System.IO;
using System.Threading;

namespace Outracks.IO
{
	public static class MakePathUnique
	{
		public static AbsoluteFilePath MakeUnique(this IFileSystem fileSystem, AbsoluteFilePath path)
		{
			return fileSystem.MakeUnique(path, i => path.Rename(CreateNumberName(path.Name, i)));
		}

		static FileName CreateNumberName(FileName original, int number)
		{
			return original
				.WithoutExtension
				.Add(number.ToString())
				.AddExtension(original.Extension);
		}

		public static DirectoryName CreateNumberName(DirectoryName original, int number)
		{
			return original.Add(number.ToString(CultureInfo.InvariantCulture));
		}

		public static T MakeUnique<T>(this IFileSystem fileSystem, T path, Func<int, T> createName, Func<T, bool> condition = null) where T : IAbsolutePath
		{
			condition = condition ?? (p => File.Exists(p.NativePath) || Directory.Exists(p.NativePath));
			int i = 1;
			var uniqueFilePath = path;
			while (condition(uniqueFilePath))
			{
				uniqueFilePath = createName(i);
				i++;
			}
			return uniqueFilePath;
		}
	}
}