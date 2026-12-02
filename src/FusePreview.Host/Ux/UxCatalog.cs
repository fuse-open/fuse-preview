using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Uno.Compiler.API;
using Uno.Compiler.API.Domain.IL;
using Uno.Compiler.API.Domain.IL.Members;
using Uno.UX.Markup.Reflection;

namespace Fuse.Preview
{
	// What UX can use from a build of the project: its types, what can be set on them, and where
	// they are declared. Written by each build the preview makes (build/preview/ux-catalog.json),
	// so an editor's language server can complete UX, go to definitions and describe them
	// without building the project itself, also after the preview stopped.
	public sealed class UxCatalog
	{
		public const int CurrentVersion = 1;

		public int Version { get; set; } = CurrentVersion;
		public List<UxType> Types { get; set; } = new List<UxType>();

		// Attached properties and events, e.g. Grid.Row, settable on any element of a type
		// compatible with Owner.
		public List<UxMember> Attached { get; set; } = new List<UxMember>();

		static readonly JsonSerializerOptions Json = new JsonSerializerOptions
		{
			PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
			DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
		};

		public static string PathFor(string projectPath) =>
			Path.Combine(PreviewConnection.PreviewDir(projectPath), "ux-catalog.json");

		// Null when there is none, or it cannot be read.
		public static UxCatalog Load(string path)
		{
			try
			{
				using (var stream = File.OpenRead(path))
				{
					var catalog = JsonSerializer.Deserialize<UxCatalog>(stream, Json);
					return catalog?.Version == CurrentVersion ? catalog : null;
				}
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException)
			{
				return null;
			}
		}

		// Through a temporary file, so a reader never gets half of it.
		public void Save(string path)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			var temporary = path + "." + Environment.ProcessId + ".tmp";
			using (var stream = File.Create(temporary))
				JsonSerializer.Serialize(stream, this, Json);
			File.Move(temporary, path, overwrite: true);
		}

		// The public types of the build that are not generic. Properties and events are those
		// a type declares itself; the base types have the rest.
		public static UxCatalog From(ICompiler compiler, IDataTypeProvider provider)
		{
			var catalog = new UxCatalog();
			var attached = new Dictionary<string, UxMember>();

			var all = compiler.Utilities.FindAllTypes();
			var types = new Dictionary<string, DataType>();
			foreach (var type in all)
				types.TryAdd(type.FullName, type);

			foreach (var type in all)
			{
				if (!type.IsPublic || type.IsGenericDefinition || type.IsGenericParameterization || type.IsGenericParameter
					|| !(type.IsClass || type.IsStruct || type.IsEnum || type.IsInterface))
					continue;

				var name = type.FullName;
				var entry = new UxType
				{
					Name = name,
					Base = type.Base != null && type.Base.FullName != "object" ? type.Base.FullName : null,
					Kind = type.IsEnum ? "enum" : type.IsStruct ? "struct" : type.IsInterface ? "interface" : "class",
					Creatable = IsCreatable(type),
					Doc = Summary(type.DocComment),
				};
				SetSource(entry, type.Source);
				PreferOwnFile(entry, type.UnoName);

				if (type.IsEnum)
					entry.Values = type.Literals.Where(l => l.IsPublic).Select(l => l.Name).ToList();

				foreach (var property in type.Properties)
				{
					if (property.IsStatic || !property.IsPublic || property.SetMethod == null || !property.SetMethod.IsPublic)
						continue;
					entry.Properties.Add(Member(property.Name, property.ReturnType.FullName, property.DocComment, property.Source));
				}

				foreach (var e in type.Events.Where(e => e.IsPublic && !e.IsStatic))
					entry.Events.Add(Member(e.Name, e.ReturnType.FullName, e.DocComment, e.Source));

				var uxType = entry.Creatable ? provider.TryGetTypeByName(name) : null;
				if (uxType != null)
				{
					// Set through the constructor, e.g. a Router's or an Each's.
					if (uxType.HasUXConstructor)
						foreach (var argument in uxType.Properties.OfType<IConstructorArgument>())
							entry.Properties.Add(new UxMember { Name = argument.Name, Type = argument.DataType.FullName });

					foreach (var property in uxType.Properties.OfType<IAttachedProperty>())
						attached.TryAdd(property.Name + " " + property.OwnerType.FullName,
							new UxMember { Name = property.Name, Type = property.DataType.FullName, Owner = property.OwnerType.FullName });
					foreach (var e in uxType.Events.OfType<IAttachedEvent>())
						attached.TryAdd(e.Name + " " + e.DeclaringType.FullName, AttachedEvent(e, types));
				}

				catalog.Types.Add(entry);
			}

			catalog.Attached = attached.Values.OrderBy(m => m.Name, StringComparer.Ordinal).ToList();
			return catalog;
		}

		// Declared by its add method (Clicked.AddHandler(Visual, ...)), whose first parameter is
		// the type of element it attaches to.
		static UxMember AttachedEvent(IAttachedEvent e, Dictionary<string, DataType> types)
		{
			var member = new UxMember { Name = e.Name, IsEvent = true };
			if (!types.TryGetValue(e.DeclaringType.FullName, out var declaring))
				return member;

			var addName = e.AddMethodName.Substring(e.AddMethodName.LastIndexOf('.') + 1);
			var add = declaring.Methods.FirstOrDefault(m => m.IsStatic && m.Name == addName && m.Parameters.Length == 2);
			if (add != null)
			{
				member.Owner = add.Parameters[0].Type.FullName;
				member.Type = add.Parameters[1].Type.FullName;
				member.Doc = Summary(declaring.DocComment);
				SetSource(member, declaring.Source);
			}
			return member;
		}

		// UX creates a class with a public constructor without parameters, or one marked
		// [UXConstructor]. Backends that flatten constructors (C++) keep them only as prototypes
		// of static factories, as CompilerDataTypeProvider knows.
		static bool IsCreatable(DataType type)
		{
			if (!type.IsClass || type.IsAbstract || type.IsStatic)
				return false;

			var constructors = type.Constructors.Count > 0
				? type.Constructors
				: type.Methods.Where(m => m.IsStatic).Select(m => m.Prototype).OfType<Constructor>().Distinct();
			return constructors.Any(c => c.IsPublic && (c.Parameters.Length == 0
				|| c.Attributes.Any(a => a.Constructor.DeclaringType.FullName == "Uno.UX.UXConstructorAttribute")));
		}

		static UxMember Member(string name, string type, string doc, Uno.Source source)
		{
			var member = new UxMember { Name = name, Type = type, Doc = Summary(doc) };
			SetSource(member, source);
			return member;
		}

		static void SetSource(UxEntry entry, Uno.Source source)
		{
			if (source == null || source.IsUnknown || !Path.IsPathRooted(source.FullPath))
				return;
			entry.File = source.FullPath;
			entry.Line = Math.Max(source.Line, 1);
		}

		// A partial class is declared in several files, and the build keeps the one it read
		// first (Panel.Freeze.uno for Panel); Panel.uno next to it is where to go.
		static void PreferOwnFile(UxEntry entry, string name)
		{
			if (entry.File == null || Path.GetFileNameWithoutExtension(entry.File) == name)
				return;
			var own = Path.Combine(Path.GetDirectoryName(entry.File), name + ".uno");
			if (!File.Exists(own))
				return;
			try
			{
				var lines = File.ReadAllLines(own);
				var declaration = new Regex(@"\b(class|struct|enum|interface)\s+" + Regex.Escape(name) + @"\b");
				var index = Array.FindIndex(lines, l => declaration.IsMatch(l));
				if (index < 0)
					return;
				entry.File = own;
				entry.Line = index + 1;
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
			}
		}

		// The first paragraph of a doc comment, without its markers.
		internal static string Summary(string comment)
		{
			if (string.IsNullOrWhiteSpace(comment))
				return null;

			var lines = comment.Replace("\r", "").Split('\n')
				.Select(l => Regex.Replace(l.Trim(), @"^(/\*\*|\*/|\*|///)\s?", "").TrimEnd('/', '*').TrimEnd())
				.ToList();

			var text = new StringBuilder();
			foreach (var line in lines.SkipWhile(l => l.Length == 0))
			{
				if (line.Length == 0 || line.StartsWith("@") || line.StartsWith("#") || line.StartsWith("```"))
					break;
				text.Append(text.Length > 0 ? " " : "").Append(line);
			}

			var summary = text.ToString().Trim();
			return summary.Length == 0 ? null : summary.Length > 600 ? summary.Substring(0, 600) + "…" : summary;
		}
	}

	public abstract class UxEntry
	{
		public string Name { get; set; }
		public string Doc { get; set; }
		public string File { get; set; }
		public int Line { get; set; }
	}

	public sealed class UxType : UxEntry
	{
		public string Base { get; set; }
		public string Kind { get; set; }
		public bool Creatable { get; set; }
		public List<UxMember> Properties { get; set; } = new List<UxMember>();
		public List<UxMember> Events { get; set; } = new List<UxMember>();
		public List<string> Values { get; set; }
	}

	public sealed class UxMember : UxEntry
	{
		public string Type { get; set; }
		public string Owner { get; set; }
		public bool IsEvent { get; set; }
	}
}
