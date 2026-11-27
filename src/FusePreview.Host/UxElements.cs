using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;

namespace Fuse.Preview
{
	// The UX element a line of a UX file belongs to, e.g. where an editor's cursor is. Elements
	// in the app know only the line their tag starts on, so a line inside a tag, or between a
	// tag's children, is taken to mean the innermost element around it.
	public sealed class UxElement
	{
		// The line the element's tag starts on.
		public int Line;

		// As written: the tag, or the class name for a ux:Class.
		public string Name;

		// For a ux:Class, the line its definition ends on; otherwise 0.
		public int ClassEndLine;

		// Null when the line is outside every element or the file cannot be read as XML; the
		// line is then used as it is.
		public static UxElement At(string path, int line)
		{
			try
			{
				using (var reader = File.OpenText(path))
					return At(reader, line);
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
			{
				return null;
			}
		}

		internal static UxElement At(TextReader text, int line)
		{
			try
			{
				return Find(text, line);
			}
			catch (XmlException)
			{
				return null;
			}
		}

		static UxElement Find(TextReader text, int line)
		{
			// UX uses prefixes such as ux: without declaring them.
			var reader = new XmlTextReader(text) { Namespaces = false, DtdProcessing = DtdProcessing.Ignore };
			var open = new Stack<UxElement>();
			UxElement found = null;
			var foundDepth = -1;

			while (reader.Read())
			{
				if (reader.NodeType == XmlNodeType.Element)
				{
					var element = new UxElement { Line = reader.LineNumber, Name = reader.Name };
					var uxClass = reader.GetAttribute("ux:Class");
					if (!string.IsNullOrEmpty(uxClass))
						element.Name = uxClass;

					// An empty element ends with its last attribute.
					var end = TagEnd(reader);

					if (reader.IsEmptyElement)
						Consider(element, uxClass, end, open.Count, line, ref found, ref foundDepth);
					else
					{
						element.ClassEndLine = string.IsNullOrEmpty(uxClass) ? 0 : -1;
						open.Push(element);
					}
				}
				else if (reader.NodeType == XmlNodeType.EndElement && open.Count > 0)
				{
					var element = open.Pop();
					var isClass = element.ClassEndLine == -1;
					element.ClassEndLine = 0;
					Consider(element, isClass ? element.Name : null, reader.LineNumber, open.Count, line, ref found, ref foundDepth);
				}
			}
			return found;
		}

		// The line in saved (the file as the preview has it) of the element that line of edited
		// (an editor's unsaved text of the file) is in, found by its place in the tree, so that
		// lines added or removed above it do not matter. Null when the line is outside every
		// element, the edited text cannot be read that far, or saved has no element of the same
		// tag in that place, e.g. while one is being added.
		public static int? SavedLine(string edited, string saved, int line)
		{
			if (edited == saved)
				return line;

			try
			{
				var path = PathAt(new StringReader(edited), line, out var tag);
				return path == null ? null : LineAt(new StringReader(saved), path, tag);
			}
			catch (XmlException)
			{
				return null;
			}
		}

		// The names in the start and end tag of the element whose tag name the position is on,
		// as editors highlight them (lines and columns from 1); empty when it is on none.
		public static List<(int Line, int Column, int Length)> TagNames(string text, int line, int column)
		{
			try
			{
				var reader = Reader(new StringReader(text));
				var open = new Stack<(int Line, int Column, int Length, bool Wanted)>();
				while (reader.Read())
				{
					if (reader.NodeType == XmlNodeType.Element)
					{
						var name = (reader.LineNumber, reader.LinePosition, reader.Name.Length);
						var wanted = name.LineNumber == line && name.LinePosition <= column && column <= name.LinePosition + name.Length;
						if (reader.IsEmptyElement)
						{
							if (wanted)
								return new List<(int, int, int)> { name };
						}
						else
							open.Push((name.LineNumber, name.LinePosition, name.Length, wanted));
					}
					else if (reader.NodeType == XmlNodeType.EndElement && open.Count > 0)
					{
						var start = open.Pop();
						var end = (reader.LineNumber, reader.LinePosition, reader.Name.Length);
						if (start.Wanted || (end.LineNumber == line && end.LinePosition <= column && column <= end.LinePosition + end.Length))
							return new List<(int, int, int)> { (start.Line, start.Column, start.Length), end };
					}
				}
			}
			catch (XmlException)
			{
			}
			return new List<(int, int, int)>();
		}

		static XmlTextReader Reader(TextReader text) =>
			new XmlTextReader(text) { Namespaces = false, DtdProcessing = DtdProcessing.Ignore, WhitespaceHandling = WhitespaceHandling.None };

		// The element the line is in, as the index among its siblings of it and each element
		// around it, outermost first. Reads no further than it needs, so the text may be broken
		// after the line, as it often is while being typed.
		static List<int> PathAt(TextReader text, int line, out string tag)
		{
			var reader = Reader(text);
			var path = new List<int>();
			var tags = new List<string>();
			var children = new List<int> { 0 };
			tag = null;

			while (reader.Read())
			{
				if (reader.NodeType == XmlNodeType.Element)
				{
					// Past the line: it is between the children of the elements still open.
					if (reader.LineNumber > line)
						break;

					var name = reader.Name;
					var index = children[children.Count - 1]++;
					var end = TagEnd(reader);
					var empty = reader.IsEmptyElement;
					if (line <= end)
					{
						path.Add(index);
						tag = name;
						return path;
					}
					if (!empty)
					{
						path.Add(index);
						tags.Add(name);
						children.Add(0);
					}
				}
				else if (reader.NodeType == XmlNodeType.EndElement && path.Count > 0)
				{
					// The line is in this element, up to and including its closing tag.
					if (reader.LineNumber >= line)
						break;
					path.RemoveAt(path.Count - 1);
					tags.RemoveAt(tags.Count - 1);
					children.RemoveAt(children.Count - 1);
				}
			}

			if (path.Count == 0)
				return null;
			tag = tags[tags.Count - 1];
			return path;
		}

		// The line of the element at path, if its tag is tag.
		static int? LineAt(TextReader text, List<int> path, string tag)
		{
			var reader = Reader(text);
			var open = new List<int>();
			var children = new List<int> { 0 };

			while (reader.Read())
			{
				if (reader.NodeType == XmlNodeType.Element)
				{
					var index = children[children.Count - 1]++;
					if (open.Count == path.Count - 1 && index == path[open.Count] && IsPrefix(open, path))
						return reader.Name == tag ? reader.LineNumber : (int?)null;
					if (!reader.IsEmptyElement)
					{
						open.Add(index);
						children.Add(0);
					}
				}
				else if (reader.NodeType == XmlNodeType.EndElement && open.Count > 0)
				{
					open.RemoveAt(open.Count - 1);
					children.RemoveAt(children.Count - 1);
				}
			}
			return null;
		}

		static bool IsPrefix(List<int> prefix, List<int> path)
		{
			for (var i = 0; i < prefix.Count; ++i)
				if (prefix[i] != path[i])
					return false;
			return true;
		}

		// The line a start tag ends on: that of its last attribute.
		static int TagEnd(XmlTextReader reader)
		{
			var end = reader.LineNumber;
			if (reader.MoveToFirstAttribute())
			{
				do end = Math.Max(end, reader.LineNumber);
				while (reader.MoveToNextAttribute());
				reader.MoveToElement();
			}
			return end;
		}

		// The deepest element whose lines include line wins.
		static void Consider(UxElement element, string uxClass, int endLine, int depth, int line,
			ref UxElement found, ref int foundDepth)
		{
			if (!string.IsNullOrEmpty(uxClass))
				element.ClassEndLine = endLine;

			if (element.Line <= line && line <= endLine && depth > foundDepth)
			{
				found = element;
				foundDepth = depth;
			}
		}
	}
}
