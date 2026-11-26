using System;
using System.Collections.Generic;
using System.Linq;
using Outracks.Simulator.Bytecode;
using Outracks.Simulator.Protocol;
using Outracks.Simulator.UXIL;
using Uno.UX.Markup;
using Uno.UX.Markup.UXIL;

namespace Outracks.Simulator.CodeGeneration
{
	public class SingleProperties
	{
		readonly Node _self;
		readonly Context _ctx;
		readonly Expression _selfExpression;

		public SingleProperties(Node self, Context ctx, Expression selfExpression = null)
		{
			_self = self;
			_ctx = ctx;
			_selfExpression = selfExpression ?? new ReadVariable(_ctx.Names[_self]);
		}

		public IEnumerable<Statement> InitializeValues()
		{
			return _self
				.SinglePropertiesWithValues()
				.Select(InitializeValue);
		}

		Statement InitializeValue(Property property)
		{
			return UpdateValue(property, property.GetValueExpression(_ctx));
		}

		Statement UpdateValue(Property prop, Expression value)
		{
			var setArgs = new[] { _selfExpression, value };

			if (prop.IsAttachedProperty())
			{
				var setMethod = prop.GetSetMethodName();

				return new CallStaticMethod(setMethod, setArgs);
			}

			if (_ctx.IsDeclaredInUx(prop))
			{
				var nameString = new StringLiteral(prop.GetMemberName().Name);
				var nameSelector = new Instantiate(TypeName.Parse("Uno.UX.Selector"), nameString);
				var origin = new StringLiteral(null); // dummy origin

				return new CallStaticMethod(
						StaticMemberName.Parse("Uno.UX.SimulatedProperties.Set"),
						_selfExpression, nameString, value, origin)
					+ new CallStaticMethod(
						StaticMemberName.Parse("Uno.UX.PropertyObject.EmulatePropertyChanged"),
						_selfExpression, nameSelector, origin);
			}

			return new WriteProperty(_selfExpression, prop.GetMemberName(), value);
		}
	}



}

