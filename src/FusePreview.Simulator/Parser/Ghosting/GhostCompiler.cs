using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Uno.UX.Markup.Reflection;

namespace Outracks.Simulator.Parser
{
	public class GhostCompiler : IDataTypeProvider
	{
		readonly IDataTypeProvider _baseCompiler;
		readonly IImmutableList<IDataType> _ghostTypes;
		readonly Dictionary<string, IDataType> _ghostTypeDict = new Dictionary<string, IDataType>();
		readonly Dictionary<string, IDataType> _nameToTypeCache = new Dictionary<string, IDataType>(); // optimization

		public GhostCompiler(IDataTypeProvider baseCompiler, IImmutableList<IDataType> ghostTypes)
		{
			_baseCompiler = baseCompiler;
			_ghostTypes = ghostTypes;
			foreach (var t in ghostTypes) _ghostTypeDict.Add(t.FullName, t);
		}

		public IDataType TryGetTypeByName(string name)
		{
			IDataType res;
			if (!_nameToTypeCache.TryGetValue(name, out res))
			{
				if (!_ghostTypeDict.TryGetValue(name, out res))
					res = _baseCompiler.TryGetTypeByName(name);
				if (res != null) _nameToTypeCache.Add(name, res);

				if (DebugEnabled && name != null && (name.IndexOf("Binding", StringComparison.Ordinal) >= 0 || name == "Fuse.Controls.Text"))
					Console.Error.WriteLine("[types] " + name + " -> " + (res == null
						? "not found"
						: res.FullName + " uxctor=" + res.HasUXConstructor
							+ " props=[" + string.Join(",", res.Properties.Select(p => p.Name)) + "]"
							+ DescribeConstructors(res)));
			}
			return res;
		}

		static readonly bool DebugEnabled = Environment.GetEnvironmentVariable("FUSE_PREVIEW_DEBUG") == "1";

		// The UX compiler looks for [UXConstructor], so show what the IL actually carries.
		static string DescribeConstructors(IDataType type)
		{
			var property = type.GetType().GetProperty("UnoDataType",
				System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
			var dataType = property == null ? null : property.GetValue(type) as Uno.Compiler.API.Domain.IL.DataType;
			if (dataType == null)
				return " ctors=? ";

			var attributes = dataType.Constructors
				.SelectMany(c => c.Attributes.Select(a => a.Constructor.DeclaringType.Name));

			return " ctors=" + dataType.Constructors.Count + " attrs=[" + string.Join(",", attributes) + "]";
		}

		public IDataType GetTypeByGenericAlias(string alias)
		{
			return _ghostTypes.FirstOrDefault(d => d.AutoGenericInfo != null && d.AutoGenericInfo.Alias == alias) ?? _baseCompiler.GetTypeByGenericAlias(alias);
		}

		public IDataType GetTypeByValueBindingAlias(string alias)
		{
			if (alias == null)
				alias = "Data"; // TODO: Was found in the CompilerReflection implementation, i don't know if it is needed. It may be a workaround for empty string...anyways, wut?

			return _ghostTypes.FirstOrDefault(d => d.ValueBindingInfo != null && d.ValueBindingInfo.Alias == alias) ?? _baseCompiler.GetTypeByValueBindingAlias(alias);
		}

		public IDataType GetAttachedPropertyTypeByName(string name)
		{
			return _baseCompiler.GetAttachedPropertyTypeByName(name);
		}

		public IEnumerable<IDataType> DataTypes
		{
			get { return _ghostTypes.Concat(_baseCompiler.DataTypes.Except(_ghostTypes, new DataTypeNameEquality())); }
		}
	}

	class DataTypeNameEquality : IEqualityComparer<IDataType>
	{
		public bool Equals(IDataType x, IDataType y)
		{
			return x.FullName == y.FullName;
		}

		public int GetHashCode(IDataType obj)
		{
			return obj.FullName.GetHashCode();
		}
	}
}
