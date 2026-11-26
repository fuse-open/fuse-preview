using System;
using System.IO;

namespace Outracks
{
	// Host flavour. The device package keeps the Uno version, which uses
	// Uno.IO streams and extern methods.
	public interface IBinaryMessage
	{
		string Type { get; }

		void WriteDataTo(BinaryWriter writer);
	}

	public static class BinaryMessage
	{
		public static Optional<T> TryParse<T>(this IBinaryMessage message, string type, Func<BinaryReader, T> action)
		{
			if (type != message.Type)
				return Optional.None<T>();

			using (var buffer = new MemoryStream())
			using (var bufferWriter = new BinaryWriter(buffer))
			{
				message.WriteDataTo(bufferWriter);
				bufferWriter.Flush();
				buffer.Seek(0, SeekOrigin.Begin);

				using (var bufferReader = new BinaryReader(buffer))
					return action(bufferReader);
			}
		}

		public static T[] SubArray<T>(this T[] data, int index, int length)
		{
			var result = new T[length];
			Array.Copy(data, index, result, 0, length);
			return result;
		}

		// maxLength guards against a peer that is not a preview app announcing a huge message;
		// with it, the type name is limited too.
		public static IBinaryMessage ReadFrom(BinaryReader reader, int maxLength = int.MaxValue)
		{
			var type = maxLength == int.MaxValue ? reader.ReadString() : ReadShortString(reader, 256);
			var length = reader.ReadInt32();
			if (length < 0 || length > maxLength)
				throw new InvalidDataException("Message " + (type.Length > 40 ? type.Substring(0, 40) : type) + " says it is " + length + " bytes long.");
			var data = reader.ReadBytes(length);
			if (data.Length != length)
				throw new EndOfStreamException();
			return Compose(type, new WriteClosure { Data = data }.Execute);
		}

		// A BinaryWriter string, refused before it is read when it is longer than maxBytes.
		static string ReadShortString(BinaryReader reader, int maxBytes)
		{
			var length = reader.Read7BitEncodedInt();
			if (length < 0 || length > maxBytes)
				throw new InvalidDataException("Message type says it is " + length + " bytes long.");
			var bytes = reader.ReadBytes(length);
			if (bytes.Length != length)
				throw new EndOfStreamException();
			return System.Text.Encoding.UTF8.GetString(bytes);
		}

		class WriteClosure
		{
			public byte[] Data;

			public void Execute(BinaryWriter writer)
			{
				writer.Write(Data);
			}
		}

		public static void WriteTo(this IBinaryMessage message, BinaryWriter writer)
		{
			using (var buffer = new MemoryStream())
			{
				using (var bufferWriter = new BinaryWriter(buffer))
				{
					message.WriteDataTo(bufferWriter);
					bufferWriter.Flush();
				}

				var data = buffer.ToArray();
				writer.Write(message.Type);
				writer.Write(data.Length);
				writer.Write(data);
			}
		}

		public static IBinaryMessage Compose(string type, Action<BinaryWriter> write)
		{
			return new ComposedMessage { Type = type, Write = write };
		}

		class ComposedMessage : IBinaryMessage
		{
			public string Type { get; set; }
			public Action<BinaryWriter> Write { get; set; }

			public void WriteDataTo(BinaryWriter writer)
			{
				Write(writer);
			}
		}
	}
}
