using System;
using Outracks;
using Outracks.Simulator;
using Uno;

namespace Fuse.Preview
{
	static class SourceToSourceReference
	{
		public static Optional<SourceReference> ToSourceReference(this Source src)
		{
			if (src.IsUnknown)
				return Optional.None();

			if (!System.IO.Path.IsPathRooted(src.FullPath))
				return Optional.None();

			return new SourceReference(src.FullPath, src.ToLocation());
		}

		public static TextPosition ToLocation(this Source src)
		{
			return new TextPosition(new LineNumber(System.Math.Max(src.Line, 1)), new CharacterNumber(System.Math.Max(src.Column + 1, 1)));
		}
	}
}