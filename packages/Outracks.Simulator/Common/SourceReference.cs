using Uno;

namespace Outracks.Simulator
{
	public class SourceReference
	{
		public SourceReference(
			string file,
			Optional<TextPosition> location)
		{
			File = file;
			Location = location;
		}

		public readonly string File;
		public readonly Optional<TextPosition> Location;
	}
}