using Uno;
using Uno.Collections;
using Uno.Compiler.ExportTargetInterop;
using Outracks.Simulator.Runtime;

namespace Outracks.Simulator.Client
{
	using Bytecode;

	// Minimal .NET reflection bindings for DOTNET preview apps (mirrors NativeReflection on C++).
	[DotNetType("System.AppDomain")]
	extern(DOTNET) sealed class ClrAppDomain
	{
		public static extern ClrAppDomain CurrentDomain { get; }
		public extern string BaseDirectory { get; }
		public extern ClrAssembly[] GetAssemblies();
	}

	[DotNetType("System.Reflection.Assembly")]
	extern(DOTNET) abstract class ClrAssembly
	{
		public virtual extern ClrType GetType(string name);
		public static extern ClrAssembly Load(string assemblyString);
	}

	[DotNetType("System.Reflection.BindingFlags")]
	extern(DOTNET) enum ClrBindingFlags
	{
		DeclaredOnly = 2,
		Instance = 4,
		Static = 8,
		Public = 16,
		NonPublic = 32,
		FlattenHierarchy = 64,
	}

	[DotNetType("System.Type")]
	extern(DOTNET) abstract class ClrType
	{
		public virtual extern string FullName { get; }
		public virtual extern ClrType BaseType { get; }
		public virtual extern bool IsValueType { get; }
		public virtual extern bool ContainsGenericParameters { get; }
		public virtual extern bool IsInstanceOfType(object o);
		public virtual extern ClrType MakeArrayType();
		public virtual extern ClrType MakeGenericType(params ClrType[] typeArguments);
		public virtual extern ClrConstructorInfo[] GetConstructors();
		public virtual extern ClrMethodInfo[] GetMethods(ClrBindingFlags bindingAttr);
		public virtual extern ClrMethodInfo GetMethod(string name);
		public virtual extern ClrMethodInfo GetMethod(string name, ClrType[] types);
		public virtual extern ClrPropertyInfo[] GetProperties();
		public virtual extern ClrPropertyInfo GetProperty(string name, ClrBindingFlags bindingAttr);
		public virtual extern ClrFieldInfo GetField(string name, ClrBindingFlags bindingAttr);
		public virtual extern ClrEventInfo GetEvent(string name);
	}

	[DotNetType("System.Reflection.ParameterInfo")]
	extern(DOTNET) class ClrParameterInfo
	{
		public virtual extern ClrType ParameterType { get; }
		public virtual extern bool HasDefaultValue { get; }
		public virtual extern object DefaultValue { get; }
	}

	[DotNetType("System.Reflection.ConstructorInfo")]
	extern(DOTNET) abstract class ClrConstructorInfo
	{
		public virtual extern ClrParameterInfo[] GetParameters();
		public virtual extern object Invoke(object[] parameters);
	}

	[DotNetType("System.Reflection.MethodInfo")]
	extern(DOTNET) abstract class ClrMethodInfo
	{
		public virtual extern string Name { get; }
		public virtual extern ClrType DeclaringType { get; }
		public virtual extern ClrParameterInfo[] GetParameters();
		public virtual extern object Invoke(object obj, object[] parameters);
		public virtual extern ClrDelegate CreateDelegate(ClrType delegateType, object target);
	}

	[DotNetType("System.Reflection.PropertyInfo")]
	extern(DOTNET) abstract class ClrPropertyInfo
	{
		public virtual extern string Name { get; }
		public virtual extern ClrType DeclaringType { get; }
		public virtual extern ClrMethodInfo GetMethod { get; }
		public virtual extern ClrMethodInfo SetMethod { get; }
	}

	[DotNetType("System.Reflection.FieldInfo")]
	extern(DOTNET) abstract class ClrFieldInfo
	{
		public virtual extern object GetValue(object obj);
	}

	[DotNetType("System.Reflection.EventInfo")]
	extern(DOTNET) abstract class ClrEventInfo
	{
		public virtual extern ClrType EventHandlerType { get; }
		public virtual extern ClrMethodInfo AddMethod { get; }
		public virtual extern void AddEventHandler(object target, ClrDelegate handler);
	}

	[DotNetType("System.Delegate")]
	extern(DOTNET) abstract class ClrDelegate
	{
		public virtual extern ClrMethodInfo Method { get; }
		public virtual extern object Target { get; }
		public static extern ClrDelegate CreateDelegate(ClrType type, object firstArgument, ClrMethodInfo method);
	}

	[DotNetType("System.Activator")]
	extern(DOTNET) static class ClrActivator
	{
		public static extern object CreateInstance(ClrType type);
	}

	[DotNetType("System.Enum")]
	extern(DOTNET) abstract class ClrEnum
	{
		public static extern object Parse(ClrType enumType, string value);
	}

	[DotNetType("System.Reflection.TargetInvocationException")]
	extern(DOTNET) sealed class ClrTargetInvocationException : Exception
	{
		public extern Exception InnerException { get; }
	}

	extern(DOTNET)
	public sealed class DotNetReflection : IReflection
	{
		bool _allAssembliesLoaded;
		readonly Dictionary<string, ClrType> _cache = new Dictionary<string, ClrType>();
		readonly Dictionary<string, ClrType> _builtins = new Dictionary<string, ClrType>
		{
			{ "object", AsClrType(typeof(object)) },
			{ "string", AsClrType(typeof(string)) },
			{ "texture2D", AsClrType(typeof(texture2D)) },
			{ "textureCube", AsClrType(typeof(textureCube)) },
			{ "bool", AsClrType(typeof(bool)) },
			{ "char", AsClrType(typeof(char)) },
			{ "byte", AsClrType(typeof(byte)) },
			{ "byte2", AsClrType(typeof(byte2)) },
			{ "byte4", AsClrType(typeof(byte4)) },
			{ "sbyte", AsClrType(typeof(sbyte)) },
			{ "sbyte2", AsClrType(typeof(sbyte2)) },
			{ "sbyte4", AsClrType(typeof(sbyte4)) },
			{ "short", AsClrType(typeof(short)) },
			{ "short2", AsClrType(typeof(short2)) },
			{ "short4", AsClrType(typeof(short4)) },
			{ "ushort", AsClrType(typeof(ushort)) },
			{ "ushort2", AsClrType(typeof(ushort2)) },
			{ "ushort4", AsClrType(typeof(ushort4)) },
			{ "int", AsClrType(typeof(int)) },
			{ "int2", AsClrType(typeof(int2)) },
			{ "int3", AsClrType(typeof(int3)) },
			{ "int4", AsClrType(typeof(int4)) },
			{ "uint", AsClrType(typeof(uint)) },
			{ "long", AsClrType(typeof(long)) },
			{ "ulong", AsClrType(typeof(ulong)) },
			{ "float", AsClrType(typeof(float)) },
			{ "float2", AsClrType(typeof(float2)) },
			{ "float3", AsClrType(typeof(float3)) },
			{ "float4", AsClrType(typeof(float4)) },
			{ "float2x2", AsClrType(typeof(float2x2)) },
			{ "float3x3", AsClrType(typeof(float3x3)) },
			{ "float4x4", AsClrType(typeof(float4x4)) },
			{ "double", AsClrType(typeof(double)) },
			{ "Uno.Object", AsClrType(typeof(object)) },
			{ "Uno.String", AsClrType(typeof(string)) },
			{ "Uno.Bool", AsClrType(typeof(bool)) },
			{ "Uno.Char", AsClrType(typeof(char)) },
			{ "Uno.Byte", AsClrType(typeof(byte)) },
			{ "Uno.SByte", AsClrType(typeof(sbyte)) },
			{ "Uno.Short", AsClrType(typeof(short)) },
			{ "Uno.UShort", AsClrType(typeof(ushort)) },
			{ "Uno.Int", AsClrType(typeof(int)) },
			{ "Uno.UInt", AsClrType(typeof(uint)) },
			{ "Uno.Long", AsClrType(typeof(long)) },
			{ "Uno.ULong", AsClrType(typeof(ulong)) },
			{ "Uno.Float", AsClrType(typeof(float)) },
			{ "Uno.Double", AsClrType(typeof(double)) },
		};

		static ClrType AsClrType(Type t)
		{
			return (ClrType)(object)t;
		}

		ClrType ResolveType(string typeName)
		{
			ClrType cached;
			if (_cache.TryGetValue(typeName, out cached))
				return cached;

			var resolved = ResolveTypeUncached(typeName);
			if (resolved == null)
				throw new TypeNotFound(typeName);

			_cache[typeName] = resolved;
			return resolved;
		}

		ClrType ResolveTypeUncached(string rawName)
		{
			if (rawName.EndsWith("[]"))
			{
				var elem = ResolveTypeUncached(rawName.Substring(0, rawName.Length - 2));
				return elem != null ? elem.MakeArrayType() : null;
			}

			ClrType builtin;
			if (_builtins.TryGetValue(rawName, out builtin))
				return builtin;

			var parsed = TypeName.Parse(rawName);
			return ResolveParsedType(parsed);
		}

		ClrType ResolveParsedType(TypeName typeName)
		{
			ClrType builtin;
			if (_builtins.TryGetValue(typeName.FullName, out builtin))
				return builtin;

			var clrFullName = typeName.WithGenericSuffix.FullName;
			var t = FindInLoadedAssemblies(clrFullName);
			if (t == null)
				return null;

			if (typeName.IsParameterizedGenericType)
			{
				var argNames = typeName.GenericArgumentsRecursively;
				var args = new List<ClrType>();
				foreach (var argName in argNames)
				{
					var resolvedArg = ResolveParsedType(argName);
					if (resolvedArg == null)
						return null;
					args.Add(resolvedArg);
				}
				t = t.MakeGenericType(args.ToArray());
			}

			if (t.ContainsGenericParameters)
				throw new InvalidOperationException("'" + typeName + "' is not a closed type");

			return t;
		}

		ClrType FindInLoadedAssemblies(string fullName)
		{
			var t = FindInCurrentAssemblies(fullName);
			if (t != null)
				return t;

			if (!_allAssembliesLoaded)
			{
				EnsureAllAssembliesLoaded();
				t = FindInCurrentAssemblies(fullName);
				if (t != null)
					return t;
			}

			return null;
		}

		void EnsureAllAssembliesLoaded()
		{
			if (_allAssembliesLoaded)
				return;
			_allAssembliesLoaded = true;

			var baseDir = ClrAppDomain.CurrentDomain.BaseDirectory;
			if (string.IsNullOrEmpty(baseDir) || !Uno.IO.Directory.Exists(baseDir))
				return;

			foreach (var file in Uno.IO.Directory.EnumerateFiles(baseDir))
			{
				var fileName = Uno.IO.Path.GetFileName(file);
				if (fileName == null || fileName.Length <= 4)
					continue;
				var lower = fileName.ToLower();
				if (!lower.EndsWith(".dll"))
					continue;
				var assemblyName = fileName.Substring(0, fileName.Length - 4);
				try
				{
					ClrAssembly.Load(assemblyName);
				}
				catch (Exception)
				{
					// Ignore native DLLs (e.g. V8Simple.dll, icu*.dll) or non-loadable assemblies.
				}
			}
		}

		static ClrType FindInCurrentAssemblies(string fullName)
		{
			var assemblies = ClrAppDomain.CurrentDomain.GetAssemblies();
			var t = FindExactOrNested(assemblies, fullName);
			if (t != null)
				return t;

			// UnoCore maps many Uno.* types onto System.* / System.Collections.* via [DotNetType].
			if (fullName.StartsWith("Uno.Collections."))
			{
				var suffix = fullName.Substring("Uno.Collections.".Length);
				t = FindExactOrNested(assemblies, "System.Collections.Generic." + suffix);
				if (t != null)
					return t;
				t = FindExactOrNested(assemblies, "System.Collections." + suffix);
				if (t != null)
					return t;
				t = FindExactOrNested(assemblies, "System.Collections.ObjectModel." + suffix);
				if (t != null)
					return t;
			}
			else if (fullName.StartsWith("Uno."))
			{
				t = FindExactOrNested(assemblies, "System." + fullName.Substring("Uno.".Length));
				if (t != null)
					return t;
			}

			return null;
		}

		static ClrType FindExactOrNested(ClrAssembly[] assemblies, string fullName)
		{
			for (int i = 0; i < assemblies.Length; i++)
			{
				var t = assemblies[i].GetType(fullName);
				if (t != null)
					return t;
			}

			// Nested CLR types use '+' instead of '.' (e.g. Outer+Inner).
			var candidate = fullName;
			while (true)
			{
				var dot = candidate.LastIndexOf('.');
				if (dot <= 0)
					break;
				candidate = candidate.Substring(0, dot) + "+" + candidate.Substring(dot + 1);
				for (int i = 0; i < assemblies.Length; i++)
				{
					var t = assemblies[i].GetType(candidate);
					if (t != null)
						return t;
				}
			}

			return null;
		}

		public object GetPropertyValue(object obj, string propertyName)
		{
			var prop = ResolveProperty(obj, propertyName);
			var getter = prop.GetMethod;
			if (getter == null)
				throw new InvalidOperationException("Property '" + prop.DeclaringType.FullName + "." + propertyName + "' has no getter");

			return InvokeMethod(getter, obj, new object[0]);
		}

		public void SetPropertyValue(object obj, string propertyName, object value)
		{
			var prop = ResolveProperty(obj, propertyName);
			var setter = prop.SetMethod;
			if (setter == null)
				throw new InvalidOperationException("Property '" + prop.DeclaringType.FullName + "." + propertyName + "' has no setter");

			InvokeMethod(setter, obj, new[] { value });
		}

		static ClrPropertyInfo ResolveProperty(object obj, string propertyName)
		{
			if (obj == null)
				throw new ArgumentNullException("obj");

			var objType = AsClrType(obj.GetType());
			var props = objType.GetProperties();

			for (var type = objType; type != null; type = type.BaseType)
			{
				for (int i = 0; i < props.Length; i++)
				{
					var p = props[i];
					if (p.DeclaringType == type && p.Name == propertyName)
						return p;
				}
			}

			throw new MemberNotFound(objType.FullName, propertyName);
		}

		public object CreateDelegate(object instance, string methodName, string[] methodArgumentTypes, string delegateTypeName)
		{
			var type = AsClrType(instance.GetType());
			ClrMethodInfo method;
			if (methodArgumentTypes != null)
			{
				var paramTypes = new ClrType[methodArgumentTypes.Length];
				for (int i = 0; i < methodArgumentTypes.Length; i++)
					paramTypes[i] = ResolveType(methodArgumentTypes[i]);
				method = type.GetMethod(methodName, paramTypes);
			}
			else
			{
				method = type.GetMethod(methodName);
			}

			if (method == null)
				throw new MemberNotFound(type.FullName, methodName);

			return method.CreateDelegate(ResolveType(delegateTypeName), instance);
		}

		public void AddEventHandler(object instance, string member, object handlerDelegate)
		{
			var type = AsClrType(instance.GetType());
			var theEvent = type.GetEvent(member);
			if (theEvent == null)
				throw new MemberNotFound(type.FullName, member);

			var del = (ClrDelegate)handlerDelegate;
			var expectedType = theEvent.EventHandlerType;
			if (del != null && expectedType != null && !expectedType.IsInstanceOfType(del))
				del = ClrDelegate.CreateDelegate(expectedType, del.Target, del.Method);

			theEvent.AddEventHandler(instance, del);
		}

		public object CallDynamic(object obj, string methodName, params object[] arguments)
		{
			var type = AsClrType(obj.GetType());
			object[] invokeArgs;
			var method = FindUnambiguousMethod(type, methodName, arguments, ClrBindingFlags.Public | ClrBindingFlags.Instance, out invokeArgs);
			return InvokeMethod(method, obj, invokeArgs);
		}

		public object CallStatic(string typeName, string methodName, params object[] arguments)
		{
			if (methodName == ".ctor")
				return Instantiate(typeName, arguments);

			var type = ResolveType(typeName);
			object[] invokeArgs;
			var method = FindUnambiguousMethod(type, methodName, arguments, ClrBindingFlags.Public | ClrBindingFlags.Static | ClrBindingFlags.FlattenHierarchy, out invokeArgs);
			return InvokeMethod(method, null, invokeArgs);
		}

		public object GetStaticPropertyOrFieldValue(string typeName, string memberName)
		{
			var type = ResolveType(typeName);
			var flags = ClrBindingFlags.Public | ClrBindingFlags.NonPublic | ClrBindingFlags.Static | ClrBindingFlags.DeclaredOnly;
			for (var t = type; t != null; t = t.BaseType)
			{
				var prop = t.GetProperty(memberName, flags);
				if (prop != null && prop.GetMethod != null)
					return InvokeMethod(prop.GetMethod, null, new object[0]);

				var field = t.GetField(memberName, flags);
				if (field != null)
					return field.GetValue(null);
			}

			throw new MemberNotFound(typeName, memberName);
		}

		public object Instantiate(string typeName, params object[] args)
		{
			var type = ResolveType(typeName);
			if (type.IsValueType && args.Length == 0)
				return ClrActivator.CreateInstance(type);

			var ctors = type.GetConstructors();
			for (int i = 0; i < ctors.Length; i++)
			{
				object[] invokeArgs;
				if (ParametersMatch(ctors[i].GetParameters(), args, out invokeArgs))
					return InvokeCtor(ctors[i], invokeArgs);
			}

			throw new MemberNotFound(type.FullName, ".ctor");
		}

		public object GetEnumValue(string enumType, string valueName)
		{
			return ClrEnum.Parse(ResolveType(enumType), valueName);
		}

		static ClrMethodInfo FindUnambiguousMethod(ClrType type, string methodName, object[] arguments, ClrBindingFlags bindingFlags, out object[] invokeArgs)
		{
			var allMethods = type.GetMethods(bindingFlags);
			for (var t = type; t != null; t = t.BaseType)
			{
				ClrMethodInfo match = null;
				object[] matchArgs = null;
				int matchCount = 0;

				for (int i = 0; i < allMethods.Length; i++)
				{
					var m = allMethods[i];
					if (m.DeclaringType != t || m.Name != methodName)
						continue;

					object[] candidateArgs;
					if (ParametersMatch(m.GetParameters(), arguments, out candidateArgs))
					{
						match = m;
						matchArgs = candidateArgs;
						matchCount++;
						if (matchCount >= 2)
							break;
					}
				}

				if (matchCount == 1)
				{
					invokeArgs = matchArgs;
					return match;
				}
				if (matchCount > 1)
					throw new UnambiguousMethodNotFound(type.FullName, methodName);
			}

			throw new MemberNotFound(type.FullName, methodName);
		}

		static bool ParametersMatch(ClrParameterInfo[] prms, object[] arguments, out object[] invokeArgs)
		{
			invokeArgs = null;
			if (arguments.Length > prms.Length)
				return false;

			for (int i = 0; i < prms.Length; i++)
			{
				var param = prms[i];
				if (i >= arguments.Length)
				{
					if (!param.HasDefaultValue)
						return false;
					continue;
				}

				var arg = arguments[i];
				if (arg == null)
				{
					if (param.ParameterType.IsValueType)
						return false;
				}
				else if (!param.ParameterType.IsInstanceOfType(arg))
				{
					return false;
				}
			}

			if (arguments.Length == prms.Length)
			{
				invokeArgs = arguments;
			}
			else
			{
				invokeArgs = new object[prms.Length];
				for (int i = 0; i < arguments.Length; i++)
					invokeArgs[i] = arguments[i];
				for (int i = arguments.Length; i < prms.Length; i++)
					invokeArgs[i] = prms[i].DefaultValue;
			}
			return true;
		}

		static object InvokeMethod(ClrMethodInfo method, object target, object[] args)
		{
			try
			{
				return method.Invoke(target, args);
			}
			catch (ClrTargetInvocationException e)
			{
				if (e.InnerException != null)
					throw e.InnerException;
				throw;
			}
		}

		static object InvokeCtor(ClrConstructorInfo ctor, object[] args)
		{
			try
			{
				return ctor.Invoke(args);
			}
			catch (ClrTargetInvocationException e)
			{
				if (e.InnerException != null)
					throw e.InnerException;
				throw;
			}
		}
	}
}
