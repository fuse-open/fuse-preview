using System;
using System.Collections.Generic;
using System.Linq;
using Uno.Compiler.API;
using Uno.Compiler.API.Domain.IL;
using Uno.UX;
using Uno.UX.Markup.Reflection;

namespace Fuse.Preview
{
	// Immutable, self-contained copy of an IDataTypeProvider (typically CompilerDataTypeProvider).
	// Copies all UX reflection metadata into lightweight detached objects so Uno's ICompiler,
	// DataType IL graph and loaded packages can be garbage-collected right after a build while
	// UX hot-reloads keep compiling against the exact same type information.
	public sealed class DetachedDataTypeProvider : IDataTypeProvider
	{
		readonly DetachedDataType[] _dataTypes;
		readonly Dictionary<string, DetachedDataType> _nameToType;
		readonly Dictionary<string, DetachedDataType> _genericAliasToType;
		readonly Dictionary<string, DetachedDataType> _valueBindingAliasToType;
		readonly Dictionary<string, DetachedDataType> _attachedPropertyTypeByName;

		DetachedDataTypeProvider(
			DetachedDataType[] dataTypes,
			Dictionary<string, DetachedDataType> nameToType,
			Dictionary<string, DetachedDataType> genericAliasToType,
			Dictionary<string, DetachedDataType> valueBindingAliasToType,
			Dictionary<string, DetachedDataType> attachedPropertyTypeByName)
		{
			_dataTypes = dataTypes;
			_nameToType = nameToType;
			_genericAliasToType = genericAliasToType;
			_valueBindingAliasToType = valueBindingAliasToType;
			_attachedPropertyTypeByName = attachedPropertyTypeByName;
		}

		public IEnumerable<IDataType> DataTypes => _dataTypes;

		public IDataType TryGetTypeByName(string name) => TryGetDetachedTypeByName(name);

		internal DetachedDataType TryGetDetachedTypeByName(string name)
		{
			if (name == null)
				return null;
			return _nameToType.TryGetValue(name, out var dt) ? dt : null;
		}

		public IDataType GetTypeByGenericAlias(string alias)
		{
			if (alias == null)
				return null;
			return _genericAliasToType.TryGetValue(alias, out var dt) ? dt : null;
		}

		public IDataType GetTypeByValueBindingAlias(string alias)
		{
			if (alias == null)
				alias = "Data";
			return _valueBindingAliasToType.TryGetValue(alias, out var dt) ? dt : null;
		}

		public IDataType GetAttachedPropertyTypeByName(string name)
		{
			if (name == null)
				return null;
			return _attachedPropertyTypeByName.TryGetValue(name, out var dt) ? dt : null;
		}

		public static DetachedDataTypeProvider Snapshot(IDataTypeProvider source) => Snapshot(source, null);

		public static DetachedDataTypeProvider Snapshot(IDataTypeProvider source, ICompiler compiler)
		{
			if (source == null)
				throw new ArgumentNullException(nameof(source));

			return new Builder(source, compiler).Build();
		}

		sealed class Builder
		{
			readonly IDataTypeProvider _source;
			readonly ICompiler _compiler;
			readonly List<IDataType> _sourceTypes = new List<IDataType>();
			readonly List<DetachedDataType> _detachedTypes = new List<DetachedDataType>();
			readonly Dictionary<IDataType, DetachedDataType> _sourceToDetached =
				new Dictionary<IDataType, DetachedDataType>(ReferenceEqualityComparer.Instance);
			readonly Dictionary<PropertySignature, DetachedProperty> _propertyPool =
				new Dictionary<PropertySignature, DetachedProperty>();
			readonly Dictionary<EventSignature, DetachedEvent> _eventPool =
				new Dictionary<EventSignature, DetachedEvent>();
			readonly HashSet<string> _attachedPropertyKeys = new HashSet<string>(StringComparer.Ordinal);
			readonly Queue<(IDataType Source, DetachedDataType Detached)> _pendingPopulation =
				new Queue<(IDataType, DetachedDataType)>();

			public Builder(IDataTypeProvider source, ICompiler compiler)
			{
				_source = source;
				_compiler = compiler;
			}

			public DetachedDataTypeProvider Build()
			{
				// Pass 1: allocate a 1:1 detached node for every source IDataType so reference
				// identity and order match the source provider.
				foreach (var src in _source.DataTypes)
				{
					if (src == null || _sourceToDetached.ContainsKey(src))
						continue;
					RegisterType(src);
				}

				var nameToType = BuildNameLookup();
				var genericAliases = BuildGenericAliasLookup();
				var valueBindingAliases = BuildValueBindingAliasLookup();

				// Pass 2: capture type hierarchy (Base/Interfaces/IsInterface) and
				// UXMissingPropertyHintAttribute before populating members.
				PopulateTypeCompatibility(nameToType);

				// Pass 3: populate cross-type links, properties, events and global resources.
				// Any type discovered only via a member reference is registered and drained too.
				while (_pendingPopulation.Count > 0)
				{
					var (src, detached) = _pendingPopulation.Dequeue();
					PopulateMembers(src, detached);
				}

				// Pass 4: capture attached property lookups preserving source precedence.
				var attachedByName = BuildAttachedPropertyLookup();

				var provider = new DetachedDataTypeProvider(
					_detachedTypes.ToArray(),
					nameToType,
					genericAliases,
					valueBindingAliases,
					attachedByName);

				foreach (var detached in _detachedTypes)
					detached.AttachProvider(provider);

				return provider;
			}

			DetachedDataType RegisterType(IDataType src)
			{
				DetachedDataType detached = src is IEnum srcEnum
					? new DetachedEnum(srcEnum)
					: new DetachedDataType(src);

				_sourceToDetached.Add(src, detached);
				_sourceTypes.Add(src);
				_detachedTypes.Add(detached);
				_pendingPopulation.Enqueue((src, detached));
				return detached;
			}

			DetachedDataType MapType(IDataType src)
			{
				if (src == null)
					return null;
				if (_sourceToDetached.TryGetValue(src, out var detached))
					return detached;
				return RegisterType(src);
			}

			Dictionary<string, DetachedDataType> BuildNameLookup()
			{
				var lookup = new Dictionary<string, DetachedDataType>(StringComparer.Ordinal);
				for (int i = 0; i < _sourceTypes.Count; i++)
				{
					var fullName = _detachedTypes[i].FullName;
					if (fullName == null || lookup.ContainsKey(fullName))
						continue;

					var resolved = _source.TryGetTypeByName(fullName);
					if (resolved != null)
						lookup[fullName] = MapType(resolved);
				}
				return lookup;
			}

			Dictionary<string, DetachedDataType> BuildGenericAliasLookup()
			{
				var lookup = new Dictionary<string, DetachedDataType>(StringComparer.Ordinal);
				foreach (var detached in _detachedTypes)
				{
					var alias = detached.AutoGenericInfo?.Alias;
					if (alias == null || lookup.ContainsKey(alias))
						continue;

					var resolved = _source.GetTypeByGenericAlias(alias);
					if (resolved != null)
						lookup[alias] = MapType(resolved);
				}
				return lookup;
			}

			Dictionary<string, DetachedDataType> BuildValueBindingAliasLookup()
			{
				var lookup = new Dictionary<string, DetachedDataType>(StringComparer.Ordinal);

				void TryAdd(string alias)
				{
					if (alias == null || lookup.ContainsKey(alias))
						return;
					var resolved = _source.GetTypeByValueBindingAlias(alias);
					if (resolved != null)
						lookup[alias] = MapType(resolved);
				}

				TryAdd("Data");
				foreach (var detached in _detachedTypes)
					TryAdd(detached.ValueBindingInfo?.Alias);

				return lookup;
			}

			void PopulateTypeCompatibility(Dictionary<string, DetachedDataType> nameToType)
			{
				if (_compiler != null)
				{
					PopulateFromCompiler(_compiler, nameToType);
					return;
				}

				// Without an ICompiler (e.g. unit tests with fake providers), compute exact
				// compatibility sets directly via source.Implements(...).
				int count = _sourceTypes.Count;
				for (int i = 0; i < count; i++)
				{
					var src = _sourceTypes[i];
					var detached = _detachedTypes[i];
					var compatible = new HashSet<DetachedDataType>(ReferenceEqualityComparer.Instance) { detached };

					for (int j = 0; j < count; j++)
					{
						if (i == j)
							continue;
						var candidate = _sourceTypes[j];
						if (count > 512 && _detachedTypes[j].IsValueType)
							continue;
						if (src.Implements(candidate))
							compatible.Add(_detachedTypes[j]);
					}

					detached.SetCompatibilitySet(compatible);
				}
			}

			void PopulateFromCompiler(ICompiler compiler, Dictionary<string, DetachedDataType> nameToType)
			{
				var unoTypes = compiler.Utilities.FindAllTypes().ToList();
				var unoToDetached = new Dictionary<DataType, DetachedDataType>(unoTypes.Count, ReferenceEqualityComparer.Instance);

				bool exactOrder = unoTypes.Count == _detachedTypes.Count;
				if (exactOrder)
				{
					for (int i = 0; i < unoTypes.Count; i++)
					{
						if (unoTypes[i].QualifiedName != _detachedTypes[i].QualifiedName ||
							unoTypes[i].FullName != _detachedTypes[i].FullName)
						{
							exactOrder = false;
							break;
						}
					}
				}

				if (exactOrder)
				{
					for (int i = 0; i < unoTypes.Count; i++)
						unoToDetached[unoTypes[i]] = _detachedTypes[i];
				}
				else
				{
					foreach (var unoType in unoTypes)
					{
						if (nameToType.TryGetValue(unoType.FullName, out var detached))
							unoToDetached[unoType] = detached;
					}
				}

				foreach (var pair in unoToDetached)
				{
					var unoType = pair.Key;
					var detached = pair.Value;

					DetachedDataType baseDetached = null;
					if (unoType.Base != null)
						unoToDetached.TryGetValue(unoType.Base, out baseDetached);

					DetachedDataType[] interfaces = Array.Empty<DetachedDataType>();
					if (unoType.Interfaces != null && unoType.Interfaces.Length > 0)
					{
						var list = new List<DetachedDataType>(unoType.Interfaces.Length);
						foreach (var iface in unoType.Interfaces)
						{
							if (iface != null && unoToDetached.TryGetValue(iface, out var detachedIface))
								list.Add(detachedIface);
						}
						if (list.Count > 0)
							interfaces = list.ToArray();
					}

					Dictionary<string, string> hints = null;
					if (unoType.Attributes != null)
					{
						foreach (var attr in unoType.Attributes)
						{
							if (attr?.Constructor?.DeclaringType?.FullName != "Uno.UX.UXMissingPropertyHintAttribute")
								continue;
							if (attr.Arguments == null || attr.Arguments.Length < 2)
								continue;
							var propName = attr.Arguments[0]?.ConstantString;
							var hint = attr.Arguments[1]?.ConstantString;
							if (propName == null)
								continue;
							hints ??= new Dictionary<string, string>(StringComparer.Ordinal);
							if (!hints.ContainsKey(propName))
								hints.Add(propName, hint);
						}
					}

					detached.SetHierarchy(unoType.IsInterface, baseDetached, interfaces, hints);
				}
			}

			void PopulateMembers(IDataType src, DetachedDataType detached)
			{
				var actualSrc = src.ActualIDataTypeImpl;
				var actualDetached = actualSrc == null || ReferenceEquals(actualSrc, src)
					? detached
					: MapType(actualSrc);

				var bootstrapper = MapType(TryRead(() => src.UXTestBootstrapper));

				IProperty[] properties = Array.Empty<IProperty>();
				var srcProps = TryRead(() => src.Properties);
				if (srcProps != null)
				{
					var list = new List<IProperty>();
					foreach (var p in srcProps)
					{
						if (p == null)
							continue;
						list.Add(SnapshotProperty(p));
					}
					if (list.Count > 0)
						properties = list.ToArray();
				}

				IEvent[] events = Array.Empty<IEvent>();
				var srcEvents = TryRead(() => src.Events);
				if (srcEvents != null)
				{
					var list = new List<IEvent>();
					foreach (var e in srcEvents)
					{
						if (e == null)
							continue;
						list.Add(SnapshotEvent(e));
					}
					if (list.Count > 0)
						events = list.ToArray();
				}

				IGlobalResource[] globals = Array.Empty<IGlobalResource>();
				var srcGlobals = TryRead(() => src.GlobalResources);
				if (srcGlobals != null)
				{
					var list = new List<IGlobalResource>();
					foreach (var g in srcGlobals)
					{
						if (g == null)
							continue;
						list.Add(new DetachedGlobalResource(
							g.FullPath,
							MapType(TryRead(() => g.DataType)),
							g.GlobalSymbol));
					}
					if (list.Count > 0)
						globals = list.ToArray();
				}

				detached.SetMembers(actualDetached, bootstrapper, properties, events, globals);
			}

			DetachedProperty SnapshotProperty(IProperty p)
			{
				var propType = TryRead(() => p.PropertyType, PropertyType.Atomic);
				var dataType = MapType(TryRead(() => p.DataType));
				var listItemType = MapType(TryRead(() => p.ListItemType))
					?? (propType == PropertyType.List ? null : dataType);
				var declaringType = MapType(TryRead(() => p.DeclaringType));

				var flags = PackPropertyFlags(p);
				var auxNameTable = TryRead(() => p.UXAuxNameTable);
				var idScope = TryRead(() => p.UXIdentifierScope, IdentifierScope.Globals);
				var argIndex = TryRead(() => p.UXArgumentIndex, -1);
				var autoBinding = TryRead(() => p.AutoBindingType, AutoBindingType.None);
				var name = p.Name;

				if (p is IAttachedProperty ap)
				{
					if (!string.IsNullOrEmpty(name))
					{
						_attachedPropertyKeys.Add(name);
						int dot = name.IndexOf('.');
						if (dot >= 0 && dot + 1 < name.Length)
							_attachedPropertyKeys.Add(name.Substring(dot + 1));
					}

					var ownerType = MapType(TryRead(() => ap.OwnerType));
					var originSetter = TryRead(() => ap.OriginSetterName);
					var setMethod = TryRead(() => ap.SetMethodName);
					var getMethod = TryRead(() => ap.GetMethodName);
					var canGet = ap.CanGet;
					var canSet = ap.CanSet;

					var sig = new PropertySignature(
						PropertyKind.Attached, name, declaringType, dataType, listItemType, ownerType,
						propType, autoBinding, idScope, argIndex, flags, canGet, canSet,
						auxNameTable, originSetter, setMethod, getMethod, null);

					if (!_propertyPool.TryGetValue(sig, out var existing))
					{
						existing = new DetachedAttachedProperty(
							name, declaringType, dataType, listItemType, ownerType,
							propType, autoBinding, idScope, argIndex, flags,
							auxNameTable, originSetter, canGet, canSet, setMethod, getMethod);
						_propertyPool.Add(sig, existing);
					}
					return existing;
				}

				if (p is IConstructorArgument ca)
				{
					var defaultValue = TryRead(() => ca.DefaultValue);
					var sig = new PropertySignature(
						PropertyKind.ConstructorArgument, name, declaringType, dataType, listItemType, null,
						propType, autoBinding, idScope, argIndex, flags, false, false,
						auxNameTable, null, null, null, defaultValue);

					if (!_propertyPool.TryGetValue(sig, out var existing))
					{
						existing = new DetachedConstructorArgument(
							name, declaringType, dataType, listItemType,
							propType, autoBinding, idScope, argIndex, flags,
							auxNameTable, defaultValue);
						_propertyPool.Add(sig, existing);
					}
					return existing;
				}

				if (p is IMutableProperty mp)
				{
					var originSetter = TryRead(() => mp.OriginSetterName);
					var canGet = mp.CanGet;
					var canSet = mp.CanSet;
					var sig = new PropertySignature(
						PropertyKind.Mutable, name, declaringType, dataType, listItemType, null,
						propType, autoBinding, idScope, argIndex, flags, canGet, canSet,
						auxNameTable, originSetter, null, null, null);

					if (!_propertyPool.TryGetValue(sig, out var existing))
					{
						existing = new DetachedMutableProperty(
							name, declaringType, dataType, listItemType,
							propType, autoBinding, idScope, argIndex, flags,
							auxNameTable, originSetter, canGet, canSet);
						_propertyPool.Add(sig, existing);
					}
					return existing;
				}

				{
					var sig = new PropertySignature(
						PropertyKind.Plain, name, declaringType, dataType, listItemType, null,
						propType, autoBinding, idScope, argIndex, flags, false, false,
						auxNameTable, null, null, null, null);

					if (!_propertyPool.TryGetValue(sig, out var existing))
					{
						existing = new DetachedProperty(
							name, declaringType, dataType, listItemType,
							propType, autoBinding, idScope, argIndex, flags,
							auxNameTable);
						_propertyPool.Add(sig, existing);
					}
					return existing;
				}
			}

			DetachedEvent SnapshotEvent(IEvent e)
			{
				var name = e.Name;
				var delegateName = TryRead(() => e.DelegateName);
				var delegateReturn = TryRead(() => e.DelegateReturnType);
				var paramTypes = CopyStrings(TryRead(() => e.DelegateParameterTypes), preserveNull: true);

				if (e is IAttachedEvent ae)
				{
					var declaringType = MapType(TryRead(() => ae.DeclaringType));
					var addMethod = TryRead(() => ae.AddMethodName);
					var removeMethod = TryRead(() => ae.RemoveMethodName);
					var sig = new EventSignature(EventKind.Attached, name, delegateName, delegateReturn, paramTypes, declaringType, addMethod, removeMethod);

					if (!_eventPool.TryGetValue(sig, out var existing))
					{
						existing = new DetachedAttachedEvent(name, delegateName, delegateReturn, paramTypes, declaringType, addMethod, removeMethod);
						_eventPool.Add(sig, existing);
					}
					return existing;
				}

				if (e is IRegularEvent)
				{
					var sig = new EventSignature(EventKind.Regular, name, delegateName, delegateReturn, paramTypes, null, null, null);
					if (!_eventPool.TryGetValue(sig, out var existing))
					{
						existing = new DetachedRegularEvent(name, delegateName, delegateReturn, paramTypes);
						_eventPool.Add(sig, existing);
					}
					return existing;
				}

				{
					var sig = new EventSignature(EventKind.Plain, name, delegateName, delegateReturn, paramTypes, null, null, null);
					if (!_eventPool.TryGetValue(sig, out var existing))
					{
						existing = new DetachedEvent(name, delegateName, delegateReturn, paramTypes);
						_eventPool.Add(sig, existing);
					}
					return existing;
				}
			}

			Dictionary<string, DetachedDataType> BuildAttachedPropertyLookup()
			{
				var lookup = new Dictionary<string, DetachedDataType>(StringComparer.Ordinal);
				foreach (var key in _attachedPropertyKeys)
				{
					var resolved = TryRead(() => _source.GetAttachedPropertyTypeByName(key));
					if (resolved != null)
						lookup[key] = MapType(resolved);
				}
				return lookup;
			}
		}

		[Flags]
		enum PropertyFlags : ushort
		{
			None = 0,
			IsUXNameProperty = 1 << 0,
			IsUXFileNameProperty = 1 << 1,
			IsUXAutoNameTableProperty = 1 << 2,
			IsUXAutoClassNameProperty = 1 << 3,
			IsActualDataTypeAvailable = 1 << 4,
			IsOfGenericArgumentType = 1 << 5,
			IsUXVerbatim = 1 << 6,
			IsConstructorArgument = 1 << 7,
		}

		static PropertyFlags PackPropertyFlags(IProperty p)
		{
			var flags = PropertyFlags.None;
			if (TryRead(() => p.IsUXNameProperty, false)) flags |= PropertyFlags.IsUXNameProperty;
			if (TryRead(() => p.IsUXFileNameProperty, false)) flags |= PropertyFlags.IsUXFileNameProperty;
			if (TryRead(() => p.IsUXAutoNameTableProperty, false)) flags |= PropertyFlags.IsUXAutoNameTableProperty;
			if (TryRead(() => p.IsUXAutoClassNameProperty, false)) flags |= PropertyFlags.IsUXAutoClassNameProperty;
			if (TryRead(() => p.IsActualDataTypeAvailable, false)) flags |= PropertyFlags.IsActualDataTypeAvailable;
			if (TryRead(() => p.IsOfGenericArgumentType, false)) flags |= PropertyFlags.IsOfGenericArgumentType;
			if (TryRead(() => p.IsUXVerbatim, false)) flags |= PropertyFlags.IsUXVerbatim;
			if (TryRead(() => p.IsConstructorArgument, false)) flags |= PropertyFlags.IsConstructorArgument;
			return flags;
		}

		static string[] CopyStrings(IEnumerable<string> values, bool preserveNull)
		{
			if (values == null)
				return preserveNull ? null : Array.Empty<string>();
			var array = values.ToArray();
			return array.Length == 0 ? Array.Empty<string>() : array;
		}

		static Literal[] CopyLiterals(IEnumerable<Literal> literals)
		{
			if (literals == null)
				return Array.Empty<Literal>();
			var list = new List<Literal>();
			try
			{
				foreach (var l in literals)
				{
					if (l != null)
						list.Add(new Literal(l.Name, l.Value));
				}
			}
			catch (Exception e) when (e is InvalidCastException || e is OverflowException)
			{
				// EnumReflector casts literal values to int via dynamic, which can fail on
				// non-UX enums with wider underlying types.
			}
			return list.Count == 0 ? Array.Empty<Literal>() : list.ToArray();
		}

		// CompilerReflection evaluates some getters lazily against raw IL fields that may be
		// absent on non-UX types (e.g. GetMethod == null on write-only attached properties, or
		// internal properties whose return type is not in FindAllTypes). Guard those during
		// eager snapshotting without swallowing unrelated errors.
		static T TryRead<T>(Func<T> getter, T fallback = default)
		{
			try
			{
				return getter();
			}
			catch (Exception e) when (e is KeyNotFoundException || e is NullReferenceException || e is InvalidOperationException)
			{
				return fallback;
			}
		}

		enum PropertyKind : byte { Plain, Mutable, ConstructorArgument, Attached }
		enum EventKind : byte { Plain, Regular, Attached }

		readonly struct PropertySignature : IEquatable<PropertySignature>
		{
			readonly PropertyKind _kind;
			readonly string _name;
			readonly DetachedDataType _declaringType;
			readonly DetachedDataType _dataType;
			readonly DetachedDataType _listItemType;
			readonly DetachedDataType _ownerType;
			readonly PropertyType _propertyType;
			readonly AutoBindingType _autoBindingType;
			readonly IdentifierScope _idScope;
			readonly int _argIndex;
			readonly PropertyFlags _flags;
			readonly bool _canGet;
			readonly bool _canSet;
			readonly string _auxNameTable;
			readonly string _originSetter;
			readonly string _setMethod;
			readonly string _getMethod;
			readonly string _defaultValue;

			public PropertySignature(
				PropertyKind kind, string name, DetachedDataType declaringType, DetachedDataType dataType,
				DetachedDataType listItemType, DetachedDataType ownerType, PropertyType propertyType,
				AutoBindingType autoBindingType, IdentifierScope idScope, int argIndex, PropertyFlags flags,
				bool canGet, bool canSet, string auxNameTable, string originSetter, string setMethod,
				string getMethod, string defaultValue)
			{
				_kind = kind;
				_name = name;
				_declaringType = declaringType;
				_dataType = dataType;
				_listItemType = listItemType;
				_ownerType = ownerType;
				_propertyType = propertyType;
				_autoBindingType = autoBindingType;
				_idScope = idScope;
				_argIndex = argIndex;
				_flags = flags;
				_canGet = canGet;
				_canSet = canSet;
				_auxNameTable = auxNameTable;
				_originSetter = originSetter;
				_setMethod = setMethod;
				_getMethod = getMethod;
				_defaultValue = defaultValue;
			}

			public bool Equals(PropertySignature other) =>
				_kind == other._kind &&
				_propertyType == other._propertyType &&
				_autoBindingType == other._autoBindingType &&
				_idScope == other._idScope &&
				_argIndex == other._argIndex &&
				_flags == other._flags &&
				_canGet == other._canGet &&
				_canSet == other._canSet &&
				ReferenceEquals(_declaringType, other._declaringType) &&
				ReferenceEquals(_dataType, other._dataType) &&
				ReferenceEquals(_listItemType, other._listItemType) &&
				ReferenceEquals(_ownerType, other._ownerType) &&
				StringComparer.Ordinal.Equals(_name, other._name) &&
				StringComparer.Ordinal.Equals(_auxNameTable, other._auxNameTable) &&
				StringComparer.Ordinal.Equals(_originSetter, other._originSetter) &&
				StringComparer.Ordinal.Equals(_setMethod, other._setMethod) &&
				StringComparer.Ordinal.Equals(_getMethod, other._getMethod) &&
				StringComparer.Ordinal.Equals(_defaultValue, other._defaultValue);

			public override bool Equals(object obj) => obj is PropertySignature other && Equals(other);

			public override int GetHashCode()
			{
				var hash = new HashCode();
				hash.Add(_kind);
				hash.Add(_name, StringComparer.Ordinal);
				hash.Add(_declaringType);
				hash.Add(_dataType);
				hash.Add(_listItemType);
				hash.Add(_ownerType);
				hash.Add(_propertyType);
				hash.Add(_autoBindingType);
				hash.Add(_idScope);
				hash.Add(_argIndex);
				hash.Add(_flags);
				hash.Add(_canGet);
				hash.Add(_canSet);
				hash.Add(_auxNameTable, StringComparer.Ordinal);
				hash.Add(_originSetter, StringComparer.Ordinal);
				hash.Add(_setMethod, StringComparer.Ordinal);
				hash.Add(_getMethod, StringComparer.Ordinal);
				hash.Add(_defaultValue, StringComparer.Ordinal);
				return hash.ToHashCode();
			}
		}

		readonly struct EventSignature : IEquatable<EventSignature>
		{
			readonly EventKind _kind;
			readonly string _name;
			readonly string _delegateName;
			readonly string _delegateReturn;
			readonly string[] _paramTypes;
			readonly DetachedDataType _declaringType;
			readonly string _addMethod;
			readonly string _removeMethod;

			public EventSignature(
				EventKind kind, string name, string delegateName, string delegateReturn,
				string[] paramTypes, DetachedDataType declaringType, string addMethod, string removeMethod)
			{
				_kind = kind;
				_name = name;
				_delegateName = delegateName;
				_delegateReturn = delegateReturn;
				_paramTypes = paramTypes;
				_declaringType = declaringType;
				_addMethod = addMethod;
				_removeMethod = removeMethod;
			}

			public bool Equals(EventSignature other)
			{
				if (_kind != other._kind ||
					!ReferenceEquals(_declaringType, other._declaringType) ||
					!StringComparer.Ordinal.Equals(_name, other._name) ||
					!StringComparer.Ordinal.Equals(_delegateName, other._delegateName) ||
					!StringComparer.Ordinal.Equals(_delegateReturn, other._delegateReturn) ||
					!StringComparer.Ordinal.Equals(_addMethod, other._addMethod) ||
					!StringComparer.Ordinal.Equals(_removeMethod, other._removeMethod))
					return false;

				if (_paramTypes == null || other._paramTypes == null)
					return _paramTypes == other._paramTypes;

				if (_paramTypes.Length != other._paramTypes.Length)
					return false;

				for (int i = 0; i < _paramTypes.Length; i++)
					if (!StringComparer.Ordinal.Equals(_paramTypes[i], other._paramTypes[i]))
						return false;

				return true;
			}

			public override bool Equals(object obj) => obj is EventSignature other && Equals(other);

			public override int GetHashCode()
			{
				var hash = new HashCode();
				hash.Add(_kind);
				hash.Add(_name, StringComparer.Ordinal);
				hash.Add(_delegateName, StringComparer.Ordinal);
				hash.Add(_delegateReturn, StringComparer.Ordinal);
				hash.Add(_declaringType);
				hash.Add(_addMethod, StringComparer.Ordinal);
				hash.Add(_removeMethod, StringComparer.Ordinal);
				if (_paramTypes != null)
				{
					hash.Add(_paramTypes.Length);
					foreach (var p in _paramTypes)
						hash.Add(p, StringComparer.Ordinal);
				}
				return hash.ToHashCode();
			}
		}

		internal class DetachedDataType : IDataType
		{
			DetachedDataTypeProvider _provider;
			DetachedDataType _actualImpl;
			DetachedDataType _uxTestBootstrapper;
			IProperty[] _properties = Array.Empty<IProperty>();
			IEvent[] _events = Array.Empty<IEvent>();
			IGlobalResource[] _globalResources = Array.Empty<IGlobalResource>();

			bool _isInterface;
			DetachedDataType _baseType;
			DetachedDataType[] _interfaces = Array.Empty<DetachedDataType>();
			Dictionary<string, string> _missingPropertyHints;
			HashSet<DetachedDataType> _compatibleTypes;

			public DetachedDataType(IDataType source)
			{
				IsFreestanding = source.IsFreestanding;
				IsGenericParametrization = source.IsGenericParametrization;
				GenericParameterCount = TryRead(() => source.GenericParameterCount, 0);
				IsInnerClass = source.IsInnerClass;
				AutoGenericInfo = source.AutoGenericInfo != null
					? new AutoGenericInfo(source.AutoGenericInfo.Alias, source.AutoGenericInfo.ArgumentProperty)
					: null;
				var vbi = TryRead(() => source.ValueBindingInfo);
				ValueBindingInfo = vbi != null
					? new ValueBindingInfo(vbi.Alias, vbi.TargetProperty, vbi.ArgumentProperty)
					: null;
				HasUXConstructor = source.HasUXConstructor;
				IsValueType = source.IsValueType;
				IsString = source.IsString;
				QualifiedName = source.QualifiedName;
				FullName = source.FullName;
				ImplicitPropertySetter = TryRead(() => source.ImplicitPropertySetter);
				UXFunctionName = source.UXFunctionName;
				UXUnaryOperatorName = source.UXUnaryOperatorName;
				UXTestBootstrapperFor = CopyStrings(TryRead(() => source.UXTestBootstrapperFor), preserveNull: false);
				Metadata = CopyStrings(TryRead(() => source.Metadata), preserveNull: true);
				ContentMode = TryRead(() => source.ContentMode, ContentMode.Default);
				IsGlobalModule = source.IsGlobalModule;
			}

			internal void AttachProvider(DetachedDataTypeProvider provider) => _provider = provider;

			internal void SetHierarchy(
				bool isInterface,
				DetachedDataType baseType,
				DetachedDataType[] interfaces,
				Dictionary<string, string> missingPropertyHints)
			{
				_isInterface = isInterface;
				_baseType = baseType;
				_interfaces = interfaces ?? Array.Empty<DetachedDataType>();
				_missingPropertyHints = missingPropertyHints;
			}

			internal void SetCompatibilitySet(HashSet<DetachedDataType> compatibleTypes) =>
				_compatibleTypes = compatibleTypes;

			internal void SetMembers(
				DetachedDataType actualImpl,
				DetachedDataType uxTestBootstrapper,
				IProperty[] properties,
				IEvent[] events,
				IGlobalResource[] globalResources)
			{
				_actualImpl = actualImpl ?? this;
				_uxTestBootstrapper = uxTestBootstrapper;
				_properties = properties ?? Array.Empty<IProperty>();
				_events = events ?? Array.Empty<IEvent>();
				_globalResources = globalResources ?? Array.Empty<IGlobalResource>();
			}

			public bool IsFreestanding { get; }
			public bool IsGenericParametrization { get; }
			public int GenericParameterCount { get; }
			public bool IsInnerClass { get; }
			public IDataType ActualIDataTypeImpl => _actualImpl;
			public AutoGenericInfo AutoGenericInfo { get; }
			public ValueBindingInfo ValueBindingInfo { get; }
			public bool HasUXConstructor { get; }
			public bool IsValueType { get; }
			public bool IsString { get; }
			public string QualifiedName { get; }
			public string FullName { get; }
			public string ImplicitPropertySetter { get; }
			public string UXFunctionName { get; }
			public string UXUnaryOperatorName { get; }
			public IEnumerable<string> UXTestBootstrapperFor { get; }
			public IDataType UXTestBootstrapper => _uxTestBootstrapper;
			public IEnumerable<string> Metadata { get; }
			public IEnumerable<IProperty> Properties => _properties;
			public IEnumerable<IEvent> Events => _events;
			public IEnumerable<IGlobalResource> GlobalResources => _globalResources;
			public ContentMode ContentMode { get; }
			public bool IsGlobalModule { get; }

			public bool Implements(IDataType interfaceType)
			{
				if (interfaceType == null)
					return false;

				var target = interfaceType as DetachedDataType;
				if (target == null || !ReferenceEquals(target._provider, _provider))
					target = _provider?.TryGetDetachedTypeByName(interfaceType.FullName);

				return target != null && IsCompatibleWith(target);
			}

			internal bool IsCompatibleWith(DetachedDataType target)
			{
				if (target == null)
					return false;

				if (_compatibleTypes != null)
					return _compatibleTypes.Contains(target);

				for (var t = this; t != null; t = t._baseType)
					if (ReferenceEquals(t, target))
						return true;

				return target._isInterface && ImplementsInterface(target);
			}

			bool ImplementsInterface(DetachedDataType interfaceType)
			{
				if (ReferenceEquals(this, interfaceType))
					return true;

				for (var bt = this; bt != null; bt = bt._baseType)
					foreach (var iface in bt._interfaces)
						if (iface.ImplementsInterface(interfaceType))
							return true;

				return false;
			}

			internal DetachedDataType ResolveActual(IDataType dt)
			{
				var actual = dt?.ActualIDataTypeImpl;
				if (actual == null)
					return null;
				if (actual is DetachedDataType detached && ReferenceEquals(detached._provider, _provider))
					return detached;
				return _provider?.TryGetDetachedTypeByName(actual.FullName);
			}

			public string GetMissingPropertyHint(string propName)
			{
				if (propName == null)
					return null;

				for (var t = this; t != null; t = t._baseType)
				{
					if (t._missingPropertyHints != null && t._missingPropertyHints.TryGetValue(propName, out var hint))
						return hint;
				}
				return null;
			}

			public override string ToString() => QualifiedName + " (detached)";
		}

		sealed class DetachedEnum : DetachedDataType, IEnum
		{
			readonly Literal[] _literals;

			public DetachedEnum(IEnum source) : base(source)
			{
				_literals = TryRead(() => CopyLiterals(source.Literals), Array.Empty<Literal>());
			}

			public IEnumerable<Literal> Literals => _literals;
		}

		class DetachedProperty : IProperty
		{
			readonly PropertyFlags _flags;
			readonly DetachedDataType _declaringType;
			readonly DetachedDataType _dataType;
			readonly DetachedDataType _listItemType;

			public DetachedProperty(
				string name,
				DetachedDataType declaringType,
				DetachedDataType dataType,
				DetachedDataType listItemType,
				PropertyType propertyType,
				AutoBindingType autoBindingType,
				IdentifierScope idScope,
				int argIndex,
				PropertyFlags flags,
				string auxNameTable)
			{
				Name = name;
				_declaringType = declaringType;
				_dataType = dataType;
				_listItemType = listItemType;
				PropertyType = propertyType;
				AutoBindingType = autoBindingType;
				UXIdentifierScope = idScope;
				UXArgumentIndex = argIndex;
				_flags = flags;
				UXAuxNameTable = auxNameTable;
			}

			public bool IsUXNameProperty => (_flags & PropertyFlags.IsUXNameProperty) != 0;
			public bool IsUXFileNameProperty => (_flags & PropertyFlags.IsUXFileNameProperty) != 0;
			public bool IsUXAutoNameTableProperty => (_flags & PropertyFlags.IsUXAutoNameTableProperty) != 0;
			public bool IsUXAutoClassNameProperty => (_flags & PropertyFlags.IsUXAutoClassNameProperty) != 0;
			public bool IsActualDataTypeAvailable => (_flags & PropertyFlags.IsActualDataTypeAvailable) != 0;
			public bool IsOfGenericArgumentType => (_flags & PropertyFlags.IsOfGenericArgumentType) != 0;
			public bool IsUXVerbatim => (_flags & PropertyFlags.IsUXVerbatim) != 0;
			public bool IsConstructorArgument => (_flags & PropertyFlags.IsConstructorArgument) != 0;

			public string UXAuxNameTable { get; }
			public IdentifierScope UXIdentifierScope { get; }
			public int UXArgumentIndex { get; }
			public IDataType ListItemType => _listItemType;
			public IDataType DeclaringType => _declaringType;
			public string Name { get; }
			public IDataType DataType => _dataType;
			public PropertyType PropertyType { get; }
			public AutoBindingType AutoBindingType { get; }

			public bool Accepts(IDataType type)
			{
				DetachedDataType target;
				if (PropertyType == PropertyType.List)
					target = _listItemType;
				else if (PropertyType == PropertyType.Reference || PropertyType == PropertyType.Atomic)
					target = _dataType;
				else
					throw new Exception();

				if (target == null)
					return false;

				var actual = target.ResolveActual(type);
				return actual != null && actual.IsCompatibleWith(target);
			}
		}

		class DetachedMutableProperty : DetachedProperty, IMutableProperty
		{
			public DetachedMutableProperty(
				string name,
				DetachedDataType declaringType,
				DetachedDataType dataType,
				DetachedDataType listItemType,
				PropertyType propertyType,
				AutoBindingType autoBindingType,
				IdentifierScope idScope,
				int argIndex,
				PropertyFlags flags,
				string auxNameTable,
				string originSetterName,
				bool canGet,
				bool canSet)
				: base(name, declaringType, dataType, listItemType, propertyType, autoBindingType, idScope, argIndex, flags, auxNameTable)
			{
				OriginSetterName = originSetterName;
				CanGet = canGet;
				CanSet = canSet;
			}

			public string OriginSetterName { get; }
			public bool CanGet { get; }
			public bool CanSet { get; }
		}

		sealed class DetachedAttachedProperty : DetachedMutableProperty, IAttachedProperty
		{
			public DetachedAttachedProperty(
				string name,
				DetachedDataType declaringType,
				DetachedDataType dataType,
				DetachedDataType listItemType,
				DetachedDataType ownerType,
				PropertyType propertyType,
				AutoBindingType autoBindingType,
				IdentifierScope idScope,
				int argIndex,
				PropertyFlags flags,
				string auxNameTable,
				string originSetterName,
				bool canGet,
				bool canSet,
				string setMethodName,
				string getMethodName)
				: base(name, declaringType, dataType, listItemType, propertyType, autoBindingType, idScope, argIndex, flags, auxNameTable, originSetterName, canGet, canSet)
			{
				OwnerType = ownerType;
				SetMethodName = setMethodName;
				GetMethodName = getMethodName;
			}

			public string SetMethodName { get; }
			public string GetMethodName { get; }
			public IDataType OwnerType { get; }
		}

		sealed class DetachedConstructorArgument : DetachedProperty, IConstructorArgument
		{
			public DetachedConstructorArgument(
				string name,
				DetachedDataType declaringType,
				DetachedDataType dataType,
				DetachedDataType listItemType,
				PropertyType propertyType,
				AutoBindingType autoBindingType,
				IdentifierScope idScope,
				int argIndex,
				PropertyFlags flags,
				string auxNameTable,
				string defaultValue)
				: base(name, declaringType, dataType, listItemType, propertyType, autoBindingType, idScope, argIndex, flags, auxNameTable)
			{
				DefaultValue = defaultValue;
			}

			public string DefaultValue { get; }
		}

		class DetachedEvent : IEvent
		{
			public DetachedEvent(string name, string delegateName, string delegateReturnType, string[] delegateParameterTypes)
			{
				Name = name;
				DelegateName = delegateName;
				DelegateReturnType = delegateReturnType;
				DelegateParameterTypes = delegateParameterTypes;
			}

			public string Name { get; }
			public string DelegateName { get; }
			public string DelegateReturnType { get; }
			public string[] DelegateParameterTypes { get; }
		}

		sealed class DetachedRegularEvent : DetachedEvent, IRegularEvent
		{
			public DetachedRegularEvent(string name, string delegateName, string delegateReturnType, string[] delegateParameterTypes)
				: base(name, delegateName, delegateReturnType, delegateParameterTypes)
			{
			}
		}

		sealed class DetachedAttachedEvent : DetachedEvent, IAttachedEvent
		{
			public DetachedAttachedEvent(
				string name,
				string delegateName,
				string delegateReturnType,
				string[] delegateParameterTypes,
				DetachedDataType declaringType,
				string addMethodName,
				string removeMethodName)
				: base(name, delegateName, delegateReturnType, delegateParameterTypes)
			{
				DeclaringType = declaringType;
				AddMethodName = addMethodName;
				RemoveMethodName = removeMethodName;
			}

			public IDataType DeclaringType { get; }
			public string AddMethodName { get; }
			public string RemoveMethodName { get; }
		}

		sealed class DetachedGlobalResource : IGlobalResource
		{
			public DetachedGlobalResource(string fullPath, DetachedDataType dataType, string globalSymbol)
			{
				FullPath = fullPath;
				DataType = dataType;
				GlobalSymbol = globalSymbol;
			}

			public string FullPath { get; }
			public IDataType DataType { get; }
			public string GlobalSymbol { get; }
		}
	}
}
