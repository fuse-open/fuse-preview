using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
	public class UxAttributesTests
	{
		const string MainView =
			"<App>\n" +                                            // 1
			"\t<StackPanel>\n" +                                   // 2
			"\t\t<Text Value=\"Title\" Color='#fff' />\n" +        // 3
			"\t\t<Rectangle Height=\"40\"\n" +                    // 4
			"\t\t\tColor=\"#F00\" />\n" +                          // 5
			"\t\t<Text Value=\"{title}\" />\n" +                   // 6
			"\t\t<Text>Written inside</Text>\n" +                  // 7
			"\t\t<Panel>\n" +                                      // 8
			"\t\t</Panel>\n" +                                     // 9
			"\t</StackPanel>\n" +                                  // 10
			"</App>\n";

		static string Set(int line, params (string, string)[] changes)
		{
			var text = UxAttributes.Set(MainView, line, null, changes, out var error);
			Assert.Null(error);
			return text;
		}

		static string Line(string text, int line) => text.Split('\n')[line - 1];

		[Fact]
		public void AnAttributeIsReplacedInItsOwnQuotes()
		{
			var text = Set(3, ("Value", "Hi & \"you\""), ("Color", "#22aa66"));
			Assert.Equal("\t\t<Text Value=\"Hi &amp; &quot;you&quot;\" Color='#22aa66' />", Line(text, 3));
		}

		[Fact]
		public void ANewAttributeGoesAfterTheLastWithoutAddingLines()
		{
			var text = Set(4, ("Margin", "8, 0, 8, 0"));
			Assert.Equal("\t\t\tColor=\"#F00\" Margin=\"8, 0, 8, 0\" />", Line(text, 5));
			Assert.Equal(MainView.Split('\n').Length, text.Split('\n').Length);

			Assert.Equal("\t\t<Panel Opacity=\"0.5\">", Line(Set(8, ("Opacity", "0.5")), 8));
		}

		[Fact]
		public void ANullValueRemovesTheAttribute()
		{
			Assert.Equal("\t\t<Rectangle\n\t\t\tColor=\"#F00\" />", string.Join("\n", Set(4, ("Height", null)).Split('\n')[3..5]));
			Assert.Equal(MainView, Set(8, ("Width", null)));
		}

		[Fact]
		public void OfSeveralTagsOnALineTheOneOfTheElementsTypeIsSet()
		{
			const string each = "<App>\n\t<Each Count=\"3\"><Text Value=\"row\" /></Each>\n</App>\n";
			Assert.Equal("\t<Each Count=\"3\"><Text Value=\"row\" FontSize=\"22\" /></Each>",
				Line(UxAttributes.Set(each, 2, "Text", new[] { ("FontSize", "22") }, out _), 2));
			Assert.Null(UxAttributes.Set(each, 2, "Rectangle", new[] { ("Width", "1") }, out var none));
			Assert.Contains("none is <Rectangle>", none);
			// One tag on the line is that element's, whatever its type is called (a ux:Class).
			Assert.Equal("\t\t<Rectangle Height=\"10\"", Line(UxAttributes.Set(MainView, 4, "MyBox", new[] { ("Height", "10") }, out _), 4));
		}

		[Fact]
		public void BindingsAndTextBetweenTheTagsAreLeftToTheFile()
		{
			Assert.Null(UxAttributes.Set(MainView, 6, null, new[] { ("Value", "x") }, out var bound));
			Assert.Contains("binding", bound);
			Assert.Null(UxAttributes.Set(MainView, 7, null, new[] { ("Value", "x") }, out var inside));
			Assert.Contains("between the tags", inside);
			Assert.Null(UxAttributes.Set(MainView, 9, null, new[] { ("Value", "x") }, out var none));
			Assert.Contains("no element", none);
		}
	}
}
