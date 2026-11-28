using Uno.Collections;
using System.IO;
using Uno;

namespace Outracks.Simulator.Bytecode
{
	public abstract class Statement
	{
		public abstract char StatementId { get; }

		public static void Write(Statement statement, BinaryWriter writer)
		{
			writer.Write(statement.StatementId);
			statement.WriteStatement(writer);
		}

		protected abstract void WriteStatement(BinaryWriter writer);

		public static readonly Func<BinaryReader, Statement> Read = _Read;

		public static Statement _Read(BinaryReader reader)
		{
			var c = reader.ReadChar();
			switch (c)
			{
				case StatementIdRegistry.NoOperation: return NoOperation.Read(reader);
				case StatementIdRegistry.Expression: return Expression.Read(reader);
				case StatementIdRegistry.Return: return Return.Read(reader);
			}
			throw new InvalidDataException();
		}

		public static Statement operator +(Statement left, Statement right)
		{
			return new CallLambda(
				new Lambda(
					Signature.Action(),
					ImmutableList<BindVariable>.Empty,
					List.Create<Statement>(left, right)));
		}
	}
}