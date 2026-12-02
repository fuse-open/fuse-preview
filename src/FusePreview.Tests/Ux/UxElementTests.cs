using System.IO;
using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
	public class UxElementTests
	{
		const string MainView =
			"<App>\n" +                                   // 1
			"\t<StackPanel>\n" +                          // 2
			"\t\t<Text Value=\"Title\" />\n" +            // 3
			"\t\t<Rectangle Height=\"40\"\n" +           // 4
			"\t\t\tColor=\"#F00\" />\n" +                 // 5
			"\t\t<MyCard Label=\"First\" />\n" +          // 6
			"\t</StackPanel>\n" +                         // 7
			"</App>\n";                                   // 8

		const string MyCard =
			"<Panel ux:Class=\"MyCard\" Height=\"70\">\n" + // 1
			"\t<string ux:Property=\"Label\" />\n" +       // 2
			"\t<Text Value=\"{ReadProperty Label}\" />\n" + // 3
			"</Panel>\n";                                  // 4

		static UxElement At(string ux, int line) => UxElement.At(new StringReader(ux), line);

		[Fact]
		public void ALineWithATagIsThatElement()
		{
			var text = At(MainView, 3);
			Assert.Equal(3, text.Line);
			Assert.Equal("Text", text.Name);
			Assert.Equal(0, text.ClassEndLine);
		}

		[Fact]
		public void ALineInsideATagIsTheElementTheTagStarts()
		{
			var rectangle = At(MainView, 5);
			Assert.Equal(4, rectangle.Line);
			Assert.Equal("Rectangle", rectangle.Name);
		}

		[Fact]
		public void AClosingTagIsItsElement()
		{
			var panel = At(MainView, 7);
			Assert.Equal(2, panel.Line);
			Assert.Equal("StackPanel", panel.Name);
		}

		[Fact]
		public void AComponentIsNamedAsUsed()
		{
			Assert.Equal("MyCard", At(MainView, 6).Name);
		}

		[Fact]
		public void AClassIsNamedAndSaysWhereItEnds()
		{
			var card = At(MyCard, 1);
			Assert.Equal(1, card.Line);
			Assert.Equal("MyCard", card.Name);
			Assert.Equal(4, card.ClassEndLine);

			Assert.Equal(0, At(MyCard, 3).ClassEndLine);
		}

		[Fact]
		public void BrokenUxIsNotAnElement()
		{
			Assert.Null(UxElement.At(new StringReader("<App>\n<Text"), 2));
			Assert.Null(At(MainView, 9));
		}

		// MainView with a comment and a blank line added, and the Rectangle's attributes joined.
		const string Edited =
			"<App>\n" +                                   // 1
			"\t<!-- Header -->\n" +                       // 2
			"\n" +                                        // 3
			"\t<StackPanel>\n" +                          // 4
			"\t\t<Text Value=\"Title\" />\n" +            // 5
			"\t\t<Rectangle Height=\"40\" Color=\"#F00\" />\n" + // 6
			"\n" +                                        // 7
			"\t\t<MyCard Label=\"First\" />\n" +          // 8
			"\t</StackPanel>\n" +                         // 9
			"</App>\n";                                   // 10

		[Fact]
		public void AnUnchangedFileKeepsItsLines()
		{
			Assert.Equal(5, UxElement.SavedLine(MainView, MainView, 5));
		}

		[Fact]
		public void AnEditedLineIsFoundInTheSavedFileByItsPlace()
		{
			Assert.Equal(3, UxElement.SavedLine(Edited, MainView, 5));
			Assert.Equal(4, UxElement.SavedLine(Edited, MainView, 6));
			Assert.Equal(6, UxElement.SavedLine(Edited, MainView, 8));
			// Between children, and a closing tag: the element around them.
			Assert.Equal(2, UxElement.SavedLine(Edited, MainView, 7));
			Assert.Equal(2, UxElement.SavedLine(Edited, MainView, 9));
			Assert.Equal(1, UxElement.SavedLine(Edited, MainView, 3));
			Assert.Null(UxElement.SavedLine(Edited, MainView, 11));
		}

		[Fact]
		public void AnElementNotSavedYetIsNotFound()
		{
			var added = MainView.Replace("\t\t<Text Value=\"Title\" />\n", "\t\t<Circle />\n\t\t<Text Value=\"Title\" />\n");
			Assert.Null(UxElement.SavedLine(added, MainView, 3));
			// Its siblings after it are in other places now, so they are not found either,
			// until the file is saved; the element around them still is.
			Assert.Null(UxElement.SavedLine(added, MainView, 4));
			Assert.Equal(2, UxElement.SavedLine(added, MainView, 8));
		}

		[Fact]
		public void TextBrokenAfterTheLineStillFindsIt()
		{
			var typing = MainView.Replace("\t</StackPanel>", "\t\t<Text Val\n\t</StackPanel>");
			Assert.Equal(4, UxElement.SavedLine(typing, MainView, 4));
			Assert.Null(UxElement.SavedLine(typing, MainView, 7));
		}

		[Fact]
		public void ATagNameIsHighlightedWithItsPair()
		{
			// Line 2 is "\t<StackPanel>"; the name starts at column 3. Line 7 is "\t</StackPanel>".
			var names = UxElement.TagNames(MainView, 2, 5);
			Assert.Equal(new[] { (2, 3, 10), (7, 4, 10) }, names);
			Assert.Equal(names, UxElement.TagNames(MainView, 7, 14));

			Assert.Equal(new[] { (3, 4, 4) }, UxElement.TagNames(MainView, 3, 4));
			Assert.Empty(UxElement.TagNames(MainView, 3, 10));
		}
	}
}
