using Uno;

namespace Outracks.Simulator
{
	public struct TextPosition
	{
		public readonly LineNumber Line;
		public readonly CharacterNumber Character;

		public TextPosition(LineNumber line, CharacterNumber character)
		{
			Line = line;
			Character = character;
		}

		public override string ToString()
		{
			return Line + ":" + Character;
		}

		public override int GetHashCode()
		{
			return Line.GetHashCode() ^ Character.GetHashCode();
		}

		public override bool Equals(object obj)
		{
			return obj is TextPosition && Equals((TextPosition)obj);
		}

		public bool Equals(TextPosition other)
		{
			return Line == other.Line && Character == other.Character;
		}

		public static bool operator ==(TextPosition a, TextPosition b)
		{
			return a.Equals(b);
		}

		public static bool operator !=(TextPosition a, TextPosition b)
		{
			return !(a == b);
		}
	}

}