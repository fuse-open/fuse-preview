using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;

namespace Fuse.Preview
{
	// The UX element a line of a UX file belongs to, e.g. where an editor's cursor is. Elements
	// in the app know only the line their tag starts on, so a line inside a tag, or between a
	// tag's children, is taken to mean the innermost element around it.
	sealed class UxElement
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
					var end = element.Line;
					if (reader.MoveToFirstAttribute())
					{
						do end = Math.Max(end, reader.LineNumber);
						while (reader.MoveToNextAttribute());
						reader.MoveToElement();
					}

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
