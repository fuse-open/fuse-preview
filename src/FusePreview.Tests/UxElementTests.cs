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
	}
}
