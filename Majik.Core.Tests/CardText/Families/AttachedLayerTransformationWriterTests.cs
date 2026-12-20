using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class AttachedLayerTransformationWriterTests
{
    private const string Name = "Kenrith's Transformation";
    private const string Line = "Enchanted creature loses all abilities and is a green Elk creature with base power and toughness 3/3.";

    [Fact]
    public void TheGeneratedAuraHasOneStaticThatAppliesThroughFourLayers()
    {
        var card = Written(Pool(Name));
        var ability = card.Definition.Faces[0].Abilities.OfType<AbilityDef.Static>().Should().ContainSingle().Which;
        ability.Effect.Parts.Select(part => part.GetType()).Should().Equal(
            typeof(LayerPart.Type), typeof(LayerPart.Color), typeof(LayerPart.Abilities), typeof(LayerPart.PtSet));
        var source = DefinitionSource.Write(card);
        source.Should().Contain("ContinuousEffectDef.Of(Selector.AttachedTo,")
            .And.Contain("TypeChange.SetCreatureForm(CardSubtype.Elk)")
            .And.Contain("ColorChange.Set(ManaColor.Green)")
            .And.Contain("LayerPart.Abilities(AbilityChange.RemoveAll)")
            .And.Contain("LayerPart.PtSet(PtFormula.Of(3, 3))");
    }

    [Theory]
    [InlineData("Enchantment", "Enchant creature\n{0}")]
    [InlineData("Enchantment — Aura", "Enchant artifact\n{0}")]
    [InlineData("Enchantment — Aura", "Enchant creature\nStation\n3+ | Flying\n{0}")]
    [InlineData("Enchantment — Aura", "Enchant creature\nChoose one —\n• {0}")]
    [InlineData("Enchantment — Aura", "Enchant creature\nCreate a token with \"{0}\"")]
    [InlineData("Enchantment — Aura", "Enchant creature\n{0} It is still an artifact.")]
    public void OnlyTheCompleteOrdinaryAbilityOfACreatureAuraIsRead(string type, string text)
    {
        var card = Row(Name, typeLine: type, text: string.Format(text, Line));
        var reader = new AttachedLayerTransformationFamily();
        reader.Read(card, Line).Should().BeNull();
        PrintedLines.Of(card).Should().OnlyContain(line => reader.Read(card, line) == null);
    }

    [Fact]
    public void AVerifiedPrintedOccurrenceRemainsAvailableBesideAQuotedCopy()
    {
        var card = Row(Name, typeLine: "Enchantment — Aura", text: $"Enchant creature\n{Line}\nCreate a token with \"\n{Line}\n\"");
        var line = PrintedLines.Of(card).Single(printed => printed.Number == 2);
        var reader = new AttachedLayerTransformationFamily();
        reader.Read(card, Line).Should().BeNull();
        reader.Read(card, line).Should().NotBeNull();
    }
}
