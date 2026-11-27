using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace Fuse.Preview
{
	// Where in a UX file a position is, as far as completing, describing or following it goes.
	public enum UxPlace
	{
		None,
		TagName,        // <Pan|  or  <|
		ClosingTag,     // </|
		AttributeName,  // <Panel Col|
		AttributeValue, // <Panel Alignment="Ce|
	}

	public sealed class UxContext
	{
		public UxPlace Place;
		// The tag being written or the attribute is on.
		public string Tag;
		public string Attribute;
		// What is typed of the name or value up to the position, and where it starts.
		public string Prefix = "";
		public int PrefixStart;
		// The attributes the tag already has.
		public HashSet<string> Attributes = new HashSet<string>();
		// The innermost element still open before the tag, e.g. for </.
		public string OpenElement;

		// Reads the text up to offset as UX. Comments, processing instructions and text are
		// skipped; the text may be broken anywhere after the offset, as while it is typed.
		public static UxContext At(string text, int offset)
		{
			offset = Math.Max(0, Math.Min(offset, text.Length));
			var context = new UxContext();
			var open = new List<string>();
			var i = 0;

			while (i < offset)
			{
				if (text[i] != '<')
				{
					i++;
					continue;
				}

				if (Starts(text, i, "<!--"))
				{
					var end = text.IndexOf("-->", i + 4, StringComparison.Ordinal);
					if (end < 0 || end + 3 > offset)
						return new UxContext { OpenElement = Last(open) };
					i = end + 3;
					continue;
				}
				if (Starts(text, i, "<?") || Starts(text, i, "<!"))
				{
					var end = text.IndexOf('>', i);
					if (end < 0 || end >= offset)
						return new UxContext { OpenElement = Last(open) };
					i = end + 1;
					continue;
				}

				var closing = i + 1 < text.Length && text[i + 1] == '/';
				var nameStart = i + (closing ? 2 : 1);
				var nameEnd = nameStart;
				while (nameEnd < offset && IsNameChar(text[nameEnd]))
					nameEnd++;
				var name = text.Substring(nameStart, nameEnd - nameStart);

				if (nameEnd >= offset)
				{
					context.Place = closing ? UxPlace.ClosingTag : UxPlace.TagName;
					context.Prefix = name;
					context.PrefixStart = nameStart;
					context.OpenElement = Last(open);
					return context;
				}

				// The rest of the tag: attributes, up to '>' or the offset.
				var attributes = new HashSet<string>();
				var j = nameEnd;
				string attribute = null;
				var afterEquals = false;
				while (j < offset)
				{
					var c = text[j];
					if (c == '"' || c == '\'')
					{
						var close = text.IndexOf(c, j + 1);
						if (close < 0 || close >= offset)
						{
							return new UxContext
							{
								Place = afterEquals && attribute != null ? UxPlace.AttributeValue : UxPlace.None,
								Tag = name,
								Attribute = attribute,
								Prefix = text.Substring(j + 1, offset - j - 1),
								PrefixStart = j + 1,
								Attributes = attributes,
								OpenElement = Last(open),
							};
						}
						j = close + 1;
						attribute = null;
						afterEquals = false;
						continue;
					}
					// A tag left unfinished while typing ends where the next one starts.
					if (c == '>' || c == '<')
						break;
					if (c == '=')
					{
						afterEquals = true;
						j++;
						continue;
					}
					if (IsNameChar(c))
					{
						var start = j;
						while (j < offset && IsNameChar(text[j]))
							j++;
						attribute = text.Substring(start, j - start);
						afterEquals = false;
						if (j >= offset)
						{
							return new UxContext
							{
								Place = UxPlace.AttributeName,
								Tag = name,
								Prefix = attribute,
								PrefixStart = start,
								Attributes = attributes,
								OpenElement = Last(open),
							};
						}
						attributes.Add(attribute);
						continue;
					}
					j++;
				}

				if (j >= offset)
				{
					// In the tag, between attributes.
					return new UxContext
					{
						Place = closing ? UxPlace.None : UxPlace.AttributeName,
						Tag = name,
						PrefixStart = offset,
						Attributes = attributes,
						OpenElement = Last(open),
					};
				}

				// The tag ends at j.
				if (text[j] == '<')
				{
					i = j;
					continue;
				}
				if (closing)
				{
					var index = open.LastIndexOf(name);
					if (index >= 0)
						open.RemoveRange(index, open.Count - index);
				}
				else if (!(j > 0 && text[j - 1] == '/'))
					open.Add(name);
				i = j + 1;
			}

			context.OpenElement = Last(open);
			return context;
		}

		static string Last(List<string> list) => list.Count > 0 ? list[list.Count - 1] : null;

		static bool Starts(string text, int at, string what) =>
			string.CompareOrdinal(text, at, what, 0, what.Length) == 0;

		public static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == ':' || c == '-';
	}

	// A ux:Class of the project: where it is, what it is based on, and its ux:Property members.
	public sealed class UxClass
	{
		public string Name;
		public string BaseTag;
		public string File;
		public int Line;
		public List<UxMember> Properties = new List<UxMember>();

		// The ux:Class and ux:InnerClass definitions in a UX file. Broken UX gives those
		// before where it breaks.
		public static List<UxClass> In(string file, string text)
		{
			var classes = new List<UxClass>();
			var open = new Stack<UxClass>();
			try
			{
				var reader = new XmlTextReader(new StringReader(text)) { Namespaces = false, DtdProcessing = DtdProcessing.Ignore };
				while (reader.Read())
				{
					if (reader.NodeType == XmlNodeType.Element)
					{
						var line = reader.LineNumber;
						var tag = reader.Name;
						var name = reader.GetAttribute("ux:Class") ?? reader.GetAttribute("ux:InnerClass");
						var property = reader.GetAttribute("ux:Property");
						var empty = reader.IsEmptyElement;

						// A ux:Property is a direct child of the class.
						if (property != null && open.Count > 0 && open.Peek() != null)
							open.Peek().Properties.Add(new UxMember { Name = property, Type = tag, File = file, Line = line });

						UxClass definition = null;
						if (!string.IsNullOrEmpty(name))
						{
							definition = new UxClass { Name = name, BaseTag = tag, File = file, Line = line };
							classes.Add(definition);
						}
						if (!empty)
							open.Push(definition);
					}
					else if (reader.NodeType == XmlNodeType.EndElement && open.Count > 0)
						open.Pop();
				}
			}
			catch (XmlException)
			{
			}
			return classes;
		}
	}

	public sealed class UxCompletion
	{
		public string Label;
		public string Detail;
		public string Doc;
		// What is inserted in place of the prefix; with ${1} where the cursor goes after.
		public string Insert;
		public UxCompletionKind Kind;
	}

	public enum UxCompletionKind { Class, Property, Event, Value, Keyword }

	public sealed class UxLocation
	{
		public string File;
		public int Line;
	}

	// Completes, describes and follows UX, from the types of the project's last build
	// (UxCatalog) and the project's own ux:Class definitions.
	public sealed class UxLanguage
	{
		static readonly string[] DefaultNamespaces = Uno.UX.Markup.Configuration.DefaultNamespaces.ToArray();

		static readonly string[] UxAttributes =
		{
			"ux:Name", "ux:Class", "ux:InnerClass", "ux:Property", "ux:Key", "ux:Value", "ux:Global",
			"ux:Ref", "ux:Template", "ux:Generate", "ux:Binding", "ux:Dependency", "ux:AutoCtor",
		};

		readonly UxCatalog _catalog;
		readonly Dictionary<string, UxType> _types;
		readonly Dictionary<string, UxClass> _classes;
		readonly List<UxCompletion> _tags;

		public UxLanguage(UxCatalog catalog, IEnumerable<UxClass> classes)
		{
			_catalog = catalog ?? new UxCatalog();
			_types = new Dictionary<string, UxType>();
			foreach (var type in _catalog.Types)
				_types.TryAdd(type.Name, type);
			_classes = new Dictionary<string, UxClass>();
			foreach (var c in classes)
				_classes.TryAdd(c.Name, c);
			_tags = TagCompletions().ToList();
		}

		public bool HasTypes => _catalog.Types.Count > 0;

		public IEnumerable<UxCompletion> Complete(UxContext context)
		{
			switch (context.Place)
			{
				case UxPlace.TagName:
					return _tags;

				case UxPlace.ClosingTag:
					return context.OpenElement == null
						? Enumerable.Empty<UxCompletion>()
						: new[] { new UxCompletion { Label = context.OpenElement, Insert = context.OpenElement + ">", Kind = UxCompletionKind.Class } };

				case UxPlace.AttributeName:
					return AttributeCompletions(context);

				case UxPlace.AttributeValue:
					return ValueCompletions(context.Tag, context.Attribute);
			}
			return Enumerable.Empty<UxCompletion>();
		}

		// The type or member the name at the position names: a tag or an attribute.
		public UxLocation Definition(UxContext context, string name)
		{
			if (context.Place == UxPlace.TagName || context.Place == UxPlace.ClosingTag)
			{
				if (_classes.TryGetValue(name, out var c))
					return new UxLocation { File = c.File, Line = c.Line };
				var type = Resolve(name);
				return type?.File != null ? new UxLocation { File = type.File, Line = type.Line } : null;
			}

			if (context.Place == UxPlace.AttributeName)
			{
				var member = FindMember(context.Tag, name);
				return member?.File != null ? new UxLocation { File = member.File, Line = member.Line } : null;
			}
			return null;
		}

		// Markdown describing the name at the position.
		public string Describe(UxContext context, string name)
		{
			if (context.Place == UxPlace.TagName || context.Place == UxPlace.ClosingTag)
			{
				if (_classes.TryGetValue(name, out var c))
				{
					var baseType = Resolve(c.BaseTag);
					return Code("ux:Class " + c.Name + " : " + c.BaseTag) + Path.GetFileName(c.File) + ":" + c.Line
						+ (baseType?.Doc != null ? "\n\n" + baseType.Doc : "");
				}
				var type = Resolve(name);
				if (type == null)
					return null;
				return Code(type.Kind + " " + type.Name + (type.Base != null ? " : " + type.Base : "")) + (type.Doc ?? "");
			}

			if (context.Place == UxPlace.AttributeName)
			{
				var member = FindMember(context.Tag, name, out var declaringType);
				if (member == null)
					return null;
				var text = new StringBuilder(Code((member.IsEvent ? "event " : "") + (member.Type ?? "") + " " + member.Name));
				if (declaringType != null)
					text.Append("Declared in `" + declaringType + "`.");
				if (member.Doc != null)
					text.Append("\n\n" + member.Doc);
				var values = member.Type != null && _types.TryGetValue(member.Type, out var t) ? t.Values : null;
				if (values != null)
					text.Append("\n\nValues: " + string.Join(", ", values.Select(v => "`" + v + "`")));
				return text.ToString();
			}
			return null;
		}

		static string Code(string text) => "```\n" + text + "\n```\n";

		// A tag as UX resolves it: a ux:Class of the project (as its base type), the name as
		// written, or in one of the default namespaces.
		public UxType Resolve(string tag)
		{
			if (string.IsNullOrEmpty(tag))
				return null;
			for (var depth = 0; depth < 16 && _classes.TryGetValue(tag, out var c); ++depth)
				tag = c.BaseTag;
			if (_types.TryGetValue(tag, out var type))
				return type;
			foreach (var ns in DefaultNamespaces)
				if (_types.TryGetValue(ns + "." + tag, out type))
					return type;
			return null;
		}

		// The type and its base types, most derived first.
		IEnumerable<UxType> Chain(UxType type)
		{
			for (var depth = 0; type != null && depth < 64; ++depth)
			{
				yield return type;
				type = type.Base != null && _types.TryGetValue(type.Base, out var b) ? b : null;
			}
		}

		// Every member the tag's element can be given as an attribute, with the type it is
		// declared on: properties and events, the ux:Property members of the project's classes,
		// and attached members whose owner the element is.
		IEnumerable<(UxMember Member, string DeclaringType)> Members(string tag)
		{
			var seen = new HashSet<string>();
			for (var depth = 0; depth < 16 && tag != null && _classes.TryGetValue(tag, out var c); ++depth)
			{
				foreach (var p in c.Properties)
					if (seen.Add(p.Name))
						yield return (p, c.Name);
				tag = c.BaseTag;
			}

			var chain = Chain(Resolve(tag)).ToList();
			foreach (var type in chain)
			{
				foreach (var p in type.Properties)
					if (seen.Add(p.Name))
						yield return (p, type.Name);
				foreach (var e in type.Events)
					if (seen.Add(e.Name))
						yield return (new UxMember { Name = e.Name, Type = e.Type, Doc = e.Doc, File = e.File, Line = e.Line, IsEvent = true }, type.Name);
			}

			var names = new HashSet<string>(chain.Select(t => t.Name));
			foreach (var a in _catalog.Attached.Where(a => a.Owner != null && names.Contains(a.Owner)))
				if (seen.Add(a.Name))
					yield return (a, null);
		}

		UxMember FindMember(string tag, string name) => FindMember(tag, name, out _);

		// By name, or an attached member by the last part of its name when only one has it.
		UxMember FindMember(string tag, string name, out string declaringType)
		{
			declaringType = null;
			var members = Members(tag).ToList();
			var match = members.FirstOrDefault(m => m.Member.Name == name);
			if (match.Member == null)
			{
				var unqualified = members.Where(m => m.Member.Name.Contains('.') && Surname(m.Member.Name) == name).ToList();
				if (unqualified.Count == 1)
					match = unqualified[0];
			}
			declaringType = match.DeclaringType;
			return match.Member;
		}

		static string Surname(string name) => name.Substring(name.LastIndexOf('.') + 1);

		IEnumerable<UxCompletion> TagCompletions()
		{
			foreach (var c in _classes.Values)
				yield return new UxCompletion
				{
					Label = c.Name,
					Detail = "ux:Class : " + c.BaseTag,
					Insert = c.Name,
					Kind = UxCompletionKind.Class,
				};

			foreach (var type in _catalog.Types.Where(t => t.Creatable && IsForUx(t)))
			{
				var label = ShortName(type);
				if (_classes.ContainsKey(label))
					continue;
				yield return new UxCompletion
				{
					Label = label,
					Detail = type.Name,
					Doc = type.Doc,
					Insert = label,
					Kind = UxCompletionKind.Class,
				};
			}
		}

		// What UX makes objects of: Fuse's and Uno.UX's types and the project's own (not Uno's
		// library types, which are no use in UX).
		bool IsForUx(UxType type)
		{
			if (type.Name.StartsWith("Fuse.") || type.Name.StartsWith("Uno.UX."))
				return Chain(type).Any(t => t.Name == "Uno.UX.PropertyObject");
			return !type.Name.StartsWith("Uno.");
		}

		// The name UX knows the type by: without its namespace when that is a default one and
		// nothing before it in the list has a type of the same name.
		string ShortName(UxType type)
		{
			var dot = type.Name.LastIndexOf('.');
			if (dot < 0)
				return type.Name;
			var surname = type.Name.Substring(dot + 1);
			return Resolve(surname) == type ? surname : type.Name;
		}

		IEnumerable<UxCompletion> AttributeCompletions(UxContext context)
		{
			var members = Members(context.Tag).ToList();
			foreach (var (member, declaringType) in members)
			{
				if (context.Attributes.Contains(member.Name))
					continue;
				yield return Attribute(member.Name, member, declaringType);

				// Grid.Row is also Row, and Gestures.Clicked Clicked, when nothing else is.
				if (member.Name.Contains('.'))
				{
					var surname = Surname(member.Name);
					if (!members.Any(m => m.Member != member && (m.Member.Name == surname || Surname(m.Member.Name) == surname))
						&& !context.Attributes.Contains(surname))
						yield return Attribute(surname, member, declaringType);
				}
			}

			foreach (var ux in UxAttributes.Where(a => !context.Attributes.Contains(a)))
				yield return new UxCompletion { Label = ux, Insert = ux + "=\"${1}\"", Kind = UxCompletionKind.Keyword };
		}

		static UxCompletion Attribute(string name, UxMember member, string declaringType) => new UxCompletion
		{
			Label = name,
			Detail = (member.Type ?? "") + (declaringType != null ? " — " + declaringType : member.Owner != null ? " — attached to " + member.Owner : ""),
			Doc = member.Doc,
			Insert = name + "=\"${1}\"",
			Kind = member.IsEvent ? UxCompletionKind.Event : UxCompletionKind.Property,
		};

		IEnumerable<UxCompletion> ValueCompletions(string tag, string attribute)
		{
			var member = attribute != null ? FindMember(tag, attribute) : null;
			if (member?.Type == null)
				return Enumerable.Empty<UxCompletion>();

			var values = member.Type == "bool"
				? new[] { "true", "false" }
				: _types.TryGetValue(member.Type, out var type) && type.Values != null ? type.Values.ToArray() : new string[0];
			return values.Select(v => new UxCompletion { Label = v, Insert = v, Detail = member.Type, Kind = UxCompletionKind.Value });
		}
	}
}
