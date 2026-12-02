using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Fuse.Preview
{
	// Sets attributes of the element whose tag starts on a line of a UX file, as the dashboard's
	// inspector saves what was tried in the app. Only that tag's text changes: the rest of the
	// file, its layout and its other attributes stay as they are, and no line is added, so the
	// lines of the elements after it stay the same.
	public static class UxAttributes
	{
		sealed class Attribute
		{
			public string Name;
			public int Start;       // where its name starts
			public int ValueStart;  // after the opening quote
			public int ValueEnd;    // at the closing quote
			public char Quote;
		}

		// The text with each (name, value) set on the element of type tag (its class's name, as
		// the inspector shows it; null for any) whose tag starts on line (from 1); a null value
		// removes the attribute. Null, with why, when it cannot be done: the line has no such tag
		// (or several tags and none of that name), an attribute is bound ({...}) or a text is
		// written between the tags.
		public static string Set(string text, int line, string tag, IEnumerable<(string Name, string Value)> changes, out string error)
		{
			error = null;
			var starts = TagStarts(text, line);
			var start = starts.FirstOrDefault(s => tag == null || Named(text, s, tag), -1);
			if (start < 0 && starts.Count == 1)
				start = starts[0];
			if (start < 0)
			{
				error = starts.Count == 0
					? "There is no element on line " + line + "."
					: "Line " + line + " has several tags and none is <" + tag + ">; change it in the file.";
				return null;
			}
			var attributes = Read(text, start, out var end, out var empty);
			if (attributes == null)
			{
				error = "The tag on line " + line + " does not end.";
				return null;
			}

			// The edits, from the end of the tag back, so the places before them stay right.
			var edits = new List<(int Start, int End, string Text)>();
			foreach (var (name, value) in changes)
			{
				var attribute = attributes.FirstOrDefault(a => a.Name == name);
				if (attribute != null && text.Substring(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart).Contains("{"))
				{
					error = name + " is set by a binding or resource there (" + text.Substring(attribute.ValueStart, attribute.ValueEnd - attribute.ValueStart) + "); change it in the file.";
					return null;
				}
				if (attribute == null && name == "Value" && !empty && Content(text, end).Trim().Length > 0)
				{
					error = "The text is written between the tags there; change it in the file.";
					return null;
				}

				if (attribute != null && value != null)
					edits.Add((attribute.ValueStart, attribute.ValueEnd, Escape(value, attribute.Quote)));
				else if (attribute != null)
				{
					// With the space before it.
					var from = attribute.Start;
					while (from > 0 && (text[from - 1] == ' ' || text[from - 1] == '\t'))
						from--;
					edits.Add((from, attribute.ValueEnd + 1, ""));
				}
				else if (value != null)
				{
					// After the last attribute, or the tag's name.
					var at = attributes.Count > 0 ? attributes.Max(a => a.ValueEnd + 1) : NameEnd(text, start);
					edits.Add((at, at, " " + name + "=\"" + Escape(value, '"') + "\""));
				}
			}

			var result = new StringBuilder(text);
			foreach (var edit in edits.OrderByDescending(e => e.Start))
			{
				result.Remove(edit.Start, edit.End - edit.Start);
				result.Insert(edit.Start, edit.Text);
			}
			return result.ToString();
		}

		// Where each start tag on the line begins.
		static List<int> TagStarts(string text, int line)
		{
			var starts = new List<int>();
			var at = 0;
			for (var l = 1; l < line; l++)
			{
				at = text.IndexOf('\n', at);
				if (at < 0)
					return starts;
				at++;
			}
			var lineEnd = text.IndexOf('\n', at);
			if (lineEnd < 0)
				lineEnd = text.Length;
			for (var i = at; i < lineEnd - 1; i++)
				if (text[i] == '<' && (char.IsLetter(text[i + 1]) || text[i + 1] == '_'))
					starts.Add(i);
			return starts;
		}

		// Whether the tag at start is tag, also written with a namespace (Fuse.Controls.Text).
		static bool Named(string text, int start, string tag)
		{
			var name = text.Substring(start + 1, NameEnd(text, start) - start - 1);
			return name == tag || name.EndsWith("." + tag) || name.EndsWith(":" + tag);
		}

		static int NameEnd(string text, int start)
		{
			var i = start + 1;
			while (i < text.Length && !char.IsWhiteSpace(text[i]) && text[i] != '>' && text[i] != '/')
				i++;
			return i;
		}

		// The tag's attributes, with where it ends ('>') and whether it is empty ("/>"); null if
		// it does not end.
		static List<Attribute> Read(string text, int start, out int end, out bool empty)
		{
			var attributes = new List<Attribute>();
			end = -1;
			empty = false;
			var i = NameEnd(text, start);
			while (i < text.Length)
			{
				var c = text[i];
				if (char.IsWhiteSpace(c))
					i++;
				else if (c == '>')
				{
					end = i;
					return attributes;
				}
				else if (c == '/' && i + 1 < text.Length && text[i + 1] == '>')
				{
					end = i + 1;
					empty = true;
					return attributes;
				}
				else
				{
					var attribute = new Attribute { Start = i };
					while (i < text.Length && text[i] != '=' && !char.IsWhiteSpace(text[i]) && text[i] != '>')
						i++;
					attribute.Name = text.Substring(attribute.Start, i - attribute.Start);
					while (i < text.Length && char.IsWhiteSpace(text[i]))
						i++;
					if (i >= text.Length || text[i] != '=')
						return null;
					i++;
					while (i < text.Length && char.IsWhiteSpace(text[i]))
						i++;
					if (i >= text.Length || (text[i] != '"' && text[i] != '\''))
						return null;
					attribute.Quote = text[i];
					attribute.ValueStart = i + 1;
					attribute.ValueEnd = text.IndexOf(attribute.Quote, attribute.ValueStart);
					if (attribute.ValueEnd < 0)
						return null;
					attributes.Add(attribute);
					i = attribute.ValueEnd + 1;
				}
			}
			return null;
		}

		// The text after the tag, up to the next tag.
		static string Content(string text, int end)
		{
			var next = text.IndexOf('<', end + 1);
			return text.Substring(end + 1, (next < 0 ? text.Length : next) - end - 1);
		}

		static string Escape(string value, char quote)
		{
			var escaped = value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
			return quote == '"' ? escaped.Replace("\"", "&quot;") : escaped.Replace("'", "&apos;");
		}
	}
}
