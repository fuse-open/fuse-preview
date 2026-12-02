using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fuse.Preview;
using Xunit;

namespace FusePreview.Tests
{
	// Completing, describing and following UX from a catalog of types and the project's classes.
	public class UxLanguageTests
	{
		static UxCatalog Catalog() => new UxCatalog
		{
			Types =
			{
				new UxType { Name = "Uno.UX.PropertyObject", Kind = "class" },
				new UxType { Name = "Fuse.Node", Base = "Uno.UX.PropertyObject", Kind = "class" },
				new UxType
				{
					Name = "Fuse.Visual", Base = "Fuse.Node", Kind = "class",
					Properties = { new UxMember { Name = "Layer", Type = "Fuse.Layer" } },
				},
				new UxType
				{
					Name = "Fuse.Elements.Element", Base = "Fuse.Visual", Kind = "class",
					Properties =
					{
						new UxMember { Name = "Alignment", Type = "Fuse.Elements.Alignment", Doc = "Where it goes.", File = "/fuse/Element.uno", Line = 12 },
						new UxMember { Name = "Visible", Type = "bool" },
					},
				},
				new UxType { Name = "Fuse.Controls.Panel", Base = "Fuse.Elements.Element", Kind = "class", Creatable = true, Doc = "A panel.", File = "/fuse/Panel.uno", Line = 3 },
				new UxType
				{
					Name = "Fuse.Controls.Text", Base = "Fuse.Elements.Element", Kind = "class", Creatable = true,
					Properties = { new UxMember { Name = "Value", Type = "string" } },
				},
				new UxType { Name = "Fuse.Elements.Alignment", Kind = "enum", Values = new List<string> { "Left", "Center", "Right" } },
				new UxType { Name = "Uno.Collections.List", Kind = "class", Creatable = true },
				new UxType { Name = "MyApp.Helper", Kind = "class", Creatable = true },
			},
			Attached =
			{
				new UxMember { Name = "Grid.Row", Type = "int", Owner = "Fuse.Visual" },
				new UxMember { Name = "Gestures.Clicked", Owner = "Fuse.Visual", IsEvent = true },
			},
		};

		static readonly UxClass Card = new UxClass
		{
			Name = "MyCard", BaseTag = "Panel", File = "/app/MyCard.ux", Line = 1,
			Properties = { new UxMember { Name = "Label", Type = "string", File = "/app/MyCard.ux", Line = 2 } },
		};

		static readonly UxLanguage Language = new UxLanguage(Catalog(), new[] { Card });

		// The text before | is read; | is the position.
		static UxContext At(string text) => UxContext.At(text.Replace("|", ""), text.IndexOf('|'));

		static List<string> Labels(string text) => Language.Complete(At(text)).Select(c => c.Label).ToList();

		[Fact]
		public void TagsAreTheCreatableTypesByTheirUxNamesAndTheProjectsClasses()
		{
			var tags = Labels("<App>\n\t<Pa|");
			Assert.Contains("Panel", tags);
			Assert.Contains("Text", tags);
			Assert.Contains("MyCard", tags);
			// The project's own Uno classes, by their full names; not Uno's library.
			Assert.Contains("MyApp.Helper", tags);
			Assert.DoesNotContain("Uno.Collections.List", tags);
			Assert.DoesNotContain("Element", tags);
		}

		[Fact]
		public void AttributesAreTheTagsInheritedAttachedAndUxOnes()
		{
			var attributes = Labels("<Text Value=\"Hi\" |");
			Assert.Contains("Alignment", attributes);
			Assert.Contains("Layer", attributes);
			Assert.Contains("Grid.Row", attributes);
			Assert.Contains("Row", attributes);
			Assert.Contains("Clicked", attributes);
			Assert.Contains("ux:Name", attributes);
			// Already there.
			Assert.DoesNotContain("Value", attributes);

			var card = Labels("<MyCard La|");
			Assert.Contains("Label", card);
			Assert.Contains("Alignment", card);

			var insert = Language.Complete(At("<Text Ali|")).First(c => c.Label == "Alignment").Insert;
			Assert.Equal("Alignment=\"${1}\"", insert);
		}

		[Fact]
		public void ValuesAreAnEnumsLiteralsOrTrueAndFalse()
		{
			Assert.Equal(new[] { "Left", "Center", "Right" }, Labels("<Panel Alignment=\"C|"));
			Assert.Equal(new[] { "true", "false" }, Labels("<Panel Visible=\"|"));
			Assert.Empty(Labels("<Text Value=\"|"));
		}

		[Fact]
		public void AClosingTagClosesTheInnermostOpenElement()
		{
			var close = Language.Complete(At("<App>\n\t<StackPanel>\n\t\t<Text />\n\t</|")).Single();
			Assert.Equal("StackPanel>", close.Insert);
		}

		[Fact]
		public void TheContextKnowsTagsAttributesAndValues()
		{
			var value = At("<Panel Color=\"#F00\" Alignment=\"Ce|");
			Assert.Equal(UxPlace.AttributeValue, value.Place);
			Assert.Equal(("Panel", "Alignment", "Ce"), (value.Tag, value.Attribute, value.Prefix));

			var attribute = At("<Panel Color=\"#F00\"\n\tAlig|");
			Assert.Equal(UxPlace.AttributeName, attribute.Place);
			Assert.Equal("Alig", attribute.Prefix);
			Assert.Contains("Color", attribute.Attributes);

			Assert.Equal(UxPlace.None, At("<Panel>Some text |").Place);
			Assert.Equal(UxPlace.None, At("<!-- <Panel |").Place);
			// A tag left unfinished ends where the next one starts.
			Assert.Equal("Text", At("<Panel Al\n<Text Va|").Tag);
		}

		[Fact]
		public void DefinitionsAreTheProjectsClassesAndTheTypesSources()
		{
			Assert.Equal(("/app/MyCard.ux", 1), Location(Language.Definition(At("<MyCard|"), "MyCard")));
			Assert.Equal(("/fuse/Panel.uno", 3), Location(Language.Definition(At("<Panel|"), "Panel")));
			Assert.Equal(("/fuse/Element.uno", 12), Location(Language.Definition(At("<MyCard Alignment|"), "Alignment")));
			Assert.Equal(("/app/MyCard.ux", 2), Location(Language.Definition(At("<MyCard Label|"), "Label")));
			Assert.Null(Language.Definition(At("<Nothing|"), "Nothing"));
		}

		static (string, int) Location(UxLocation l) => (l.File, l.Line);

		[Fact]
		public void DescriptionsSayWhatAndWhere()
		{
			Assert.Contains("class Fuse.Controls.Panel : Fuse.Elements.Element", Language.Describe(At("<Panel|"), "Panel"));
			Assert.Contains("A panel.", Language.Describe(At("<Panel|"), "Panel"));
			Assert.Contains("ux:Class MyCard : Panel", Language.Describe(At("<MyCard|"), "MyCard"));

			var alignment = Language.Describe(At("<Panel Alignment|"), "Alignment");
			Assert.Contains("Fuse.Elements.Alignment Alignment", alignment);
			Assert.Contains("Declared in `Fuse.Elements.Element`", alignment);
			Assert.Contains("`Center`", alignment);
			Assert.NotNull(Language.Describe(At("<Panel Clicked|"), "Clicked"));
		}

		[Fact]
		public void ClassesAndTheirPropertiesAreReadFromUx()
		{
			var classes = UxClass.In("/app/Cards.ux",
				"<Panel ux:Class=\"MyCard\">\n" +
				"\t<string ux:Property=\"Label\" />\n" +
				"\t<Panel ux:InnerClass=\"Inner\">\n" +
				"\t\t<float ux:Property=\"Size\" />\n" +
				"\t</Panel>\n" +
				"\t<Text ux:Property=\"NotDirect\" />\n" +
				"</Panel>\n<Broken");

			Assert.Equal(new[] { "MyCard", "Inner" }, classes.Select(c => c.Name));
			Assert.Equal(new[] { "Label", "NotDirect" }, classes[0].Properties.Select(p => p.Name));
			Assert.Equal(("Size", "float", 4), (classes[1].Properties[0].Name, classes[1].Properties[0].Type, classes[1].Properties[0].Line));
		}

		[Fact]
		public void DocSummariesAreTheFirstParagraphWithoutMarkers()
		{
			Assert.Equal("Lays out its children. One after the other.",
				UxCatalog.Summary("/** Lays out its children.\n\t\tOne after the other.\n\n\t\t## Example\n\t\t<Panel />\n\t*/"));
			Assert.Equal("Short.", UxCatalog.Summary("/// Short.\n/// @see Other"));
			Assert.Null(UxCatalog.Summary("  "));
		}

		[Fact]
		public void TheCatalogIsSavedAndLoaded()
		{
			var path = Path.Combine(TempDir.Create(), "build", "preview", "ux-catalog.json");
			Catalog().Save(path);
			var loaded = UxCatalog.Load(path);
			Assert.Equal(Catalog().Types.Count, loaded.Types.Count);
			Assert.Equal("Fuse.Visual", loaded.Attached[0].Owner);
			Assert.Equal(new[] { "Left", "Center", "Right" }, loaded.Types.Single(t => t.Name == "Fuse.Elements.Alignment").Values);
			Assert.Null(UxCatalog.Load(path + ".missing"));
			Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(path))), true);
		}
	}
}
