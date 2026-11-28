using System.IO;
using Uno;

namespace Outracks.Simulator.Bytecode
{
	public class BlobLiteral : Literal
	{
		public readonly byte[] Bytes;

		public override char LiteralId { get { return LiteralIdRegistry.BlobLiteral; } }

		public BlobLiteral(byte[] bytes)
		{
			Bytes = bytes;
		}

		public override string ToString()
		{
			return "new byte[" + Bytes.Length + "]";
		}

		protected override void WriteLiteral(BinaryWriter writer)
		{
			writer.Write(Bytes.Length);
			writer.Write(Bytes);
		}

		new public static BlobLiteral Read(BinaryReader reader)
		{
			var length = reader.ReadInt32();
			var bytes = reader.ReadBytes(length);
			return new BlobLiteral(bytes);
		}
	}

	public class BooleanLiteral : Literal
	{
		public readonly bool BooleanValue;

		public override char LiteralId { get { return LiteralIdRegistry.BooleanLiteral; } }

		public BooleanLiteral(bool booleanValue)
		{
			BooleanValue = booleanValue;
		}

		public override string ToString()
		{
			return BooleanValue.ToString();
		}

		protected override void WriteLiteral(BinaryWriter writer)
		{
			writer.Write(BooleanValue);
		}

		new public static BooleanLiteral Read(BinaryReader reader)
		{
			return new BooleanLiteral(
				reader.ReadBoolean());
		}
	}

	public class StringLiteral : Literal
	{
		public readonly string StringValue;

		public override char LiteralId { get { return LiteralIdRegistry.StringLiteral; } }

		public StringLiteral(string stringValue)
		{
			StringValue = stringValue;
		}

		public override string ToString()
		{
			return "\"" + StringValue + "\"";
		}

		// Written as an Optional, so a null string survives the trip.
		protected override void WriteLiteral(BinaryWriter writer)
		{
			Optional.Write(writer, StringValue.ToOptional(), WriteString);
		}

		static void WriteString(string str, BinaryWriter writer)
		{
			writer.Write(str);
		}

		new public static StringLiteral Read(BinaryReader reader)
		{
			var maybeString = Optional.Read(reader, Serialization.ReadString);
			return new StringLiteral(
				maybeString.HasValue
					? maybeString.Value
					: null);
		}
	}

	public enum NumberType
	{
		Double,
		Float,
		Int,
		UInt,
		Short,
		UShort,
		SByte,
		Byte,
	}

	public class NumberLiteral : Literal
	{
		public readonly NumberType NumberType;
		public readonly double DoubleValue;

		public override char LiteralId { get { return LiteralIdRegistry.NumberLiteral; } }

		public NumberLiteral(NumberType numberType, double doubleValue)
		{
			DoubleValue = doubleValue;
			NumberType = numberType;
		}

		public override string ToString()
		{
			return DoubleValue.ToString();
		}

		protected override void WriteLiteral(BinaryWriter writer)
		{
			writer.Write((int) NumberType);
			writer.Write(DoubleValue);
		}

		new public static NumberLiteral Read(BinaryReader reader)
		{
			var numberType = (NumberType)reader.ReadInt32();
			var doubleValue = reader.ReadDouble();
			return new NumberLiteral(
				numberType,
				doubleValue);
		}
	}

	public class EnumLiteral : Literal
	{
		public readonly StaticMemberName Value;

		public override char LiteralId { get { return LiteralIdRegistry.EnumLiteral; } }

		public EnumLiteral(StaticMemberName value)
		{
			Value = value;
		}

		public override string ToString()
		{
			return Value.ToString();
		}

		protected override void WriteLiteral(BinaryWriter writer)
		{
			StaticMemberName.Write(Value, writer);
		}

		new public static EnumLiteral Read(BinaryReader reader)
		{
			return new EnumLiteral(
				StaticMemberName.Read(reader));
		}
	}
}