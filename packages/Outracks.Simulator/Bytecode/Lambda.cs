using System;
using System.IO;
using Uno.Collections;
using Uno;
using Uno.Text;

namespace Outracks.Simulator.Bytecode
{
	public sealed class BindVariable
	{
		public readonly Variable Variable;
		public readonly Expression Expression;

		public BindVariable(Variable variable, Expression expression)
		{
			Variable = variable;
			Expression = expression;
		}

		public override string ToString()
		{
			return "var " + Variable.Name + " = " + Expression;
		}

		public static readonly Action<BindVariable, BinaryWriter> Write = _Write;

		public static void _Write(BindVariable s, BinaryWriter writer)
		{
			Variable.Write(s.Variable, writer);
			Expression.Write(s.Expression, writer);
		}

		public static readonly Func<BinaryReader, BindVariable> Read = _Read;

		public static BindVariable _Read(BinaryReader reader)
		{
			var variable = Variable.Read(reader);
			var expression = Expression.Read(reader);
			return new BindVariable(
				variable,
				expression);
		}
	}

	public sealed class Lambda : Expression
	{
		public readonly Signature Signature;
		public readonly ImmutableList<BindVariable> LocalVariables;
		public readonly ImmutableList<Statement> Statements;

		public override char ExpressionId { get { return ExpressionIdRegistry.Lambda; } }

		// 0: not known yet, 1: reads no variable from outside itself, 2: does.
		int _closed;

		/** Whether the lambda reads no variable from an enclosing scope, so it needs none. */
		public bool IsClosed
		{
			get
			{
				if (_closed == 0)
					_closed = FreeVariables.Any(this, new List<string>()) ? 2 : 1;
				return _closed == 1;
			}
		}

		public Lambda(
			Signature signature,
			IEnumerable<BindVariable> localVariables,
			IEnumerable<Statement> statements)
			: this(signature, localVariables.ToImmutableList(), statements.ToImmutableList())
		{ }

		public Lambda(
			Signature signature,
			ImmutableList<BindVariable> localVariables,
			ImmutableList<Statement> statements)
		{
			Signature = signature;
			LocalVariables = localVariables;
			Statements = statements;
		}

		public override string ToString()
		{
			var code = new StringBuilder();
			foreach (var stmnt in LocalVariables)
				code.Append(AddStatementSeparator(stmnt));
			foreach (var stmnt in Statements)
				code.Append(AddStatementSeparator(stmnt));

			return Signature + " => \n" +
				"{\n" +
					code.ToString().Indent() +
				"\n}";
		}

		static string AddStatementSeparator(object s)
		{
			return s + ";\n";
		}

		public static void Write(Lambda l, BinaryWriter writer)
		{
			Signature.Write(l.Signature, writer);
			List.Write(writer, l.LocalVariables, BindVariable.Write);
			List.Write(writer, l.Statements, Statement.Write);
		}

		protected override void WriteExpression(BinaryWriter writer)
		{
			Lambda.Write(this, writer);
		}

		new public static Lambda Read(BinaryReader reader)
		{
			var signature = Signature.Read(reader);
			var localVariables = List.Read(reader, BindVariable.Read);
			var statements = List.Read(reader, Statement.Read);
			return new Lambda(
				signature,
				localVariables,
				statements);
		}
	}
}