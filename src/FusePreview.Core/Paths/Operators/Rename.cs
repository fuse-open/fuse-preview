namespace Outracks.IO
{
	public static class RenamePath
	{

		public static AbsoluteFilePath Rename(this AbsoluteFilePath path, FileName newName)
		{
			return new AbsoluteFilePath(newName, path.ContainingDirectory);
		}

		public static AbsoluteDirectoryPath Rename(this AbsoluteDirectoryPath path, DirectoryName newName)
		{
			return new AbsoluteDirectoryPath(newName, path.ContainingDirectory);
		}
	}
}
