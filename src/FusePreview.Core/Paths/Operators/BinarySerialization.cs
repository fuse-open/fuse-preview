using System.IO;

namespace Outracks.IO
{
	public partial class AbsoluteFilePath
	{
	}

	public partial class AbsoluteDirectoryPath
	{

		public static void Write(BinaryWriter writer, AbsoluteDirectoryPath path)
		{
			writer.Write(path.NativePath);
		}
	}
}
