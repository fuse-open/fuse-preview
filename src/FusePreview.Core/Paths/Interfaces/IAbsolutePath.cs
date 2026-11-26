namespace Outracks.IO
{
	public interface IAbsolutePath : IPath, IMatchTypes<AbsoluteFilePath, AbsoluteDirectoryPath>
	{

		string NativePath { get; }

		AbsoluteDirectoryPath ContainingDirectory { get; }
	}
}