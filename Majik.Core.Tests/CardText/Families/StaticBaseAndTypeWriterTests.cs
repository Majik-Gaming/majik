using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class StaticBaseAndTypeWriterTests
{
    private readonly StaticBaseAndTypeFamily _family = new();

    [Theory]
    [InlineData("Instant", "Creatures you control have base power and toughness 2/2.")]
    [InlineData("Enchantment", "All creatures lose all abilities and have base power and toughness 1/1 during your turn.")]
    [InlineData("Artifact", "Creatures with flying have base power and toughness 2/2.")]
    [InlineData("Creature", "Creatures with power 3 or greater have base power and toughness 1/1.")]
    [InlineData("Artifact", "Creatures you control have base power and toughness X/X.")]
    [InlineData("Enchantment", "Creatures you control are the chosen type in addition to their other types.")]
    [InlineData("Creature", "Other Villains you control are Heros in addition to their other types.")]
    [InlineData("Creature", "Creatures you control are Forests in addition to their other types.")]
    [InlineData("Enchantment", "Enchanted land is an Island.")]
    [InlineData("Enchantment — Aura", "Enchanted land is a Island.")]
    [InlineData("Creature", "Nonbasic lands are Deserts.")]
    [InlineData("Creature", "Nonbasic lands are Islands until end of turn.")]
    [InlineData("Creature", "Each land is a Swamp in addition to their other land types.")]
    [InlineData("Creature", "Enchanted land is an Island and has \"{T}: Add {U}\".")]
    [InlineData("Creature", "Creatures you control are Slivers in addition to their other types. The same is true for creature spells you control.")]
    [InlineData("Artifact", "Other creatures have base power and toughness 3/3 until end of turn.")]
    [InlineData("Enchantment", "Enchanted creature has base power and toughness 0/2.")]
    [InlineData("Creature", "Creatures you control with base power and toughness 2/2 have base power and toughness 2/3 and have flying.")]
    public void OnlyAWholeUnconditionalStaticAbilityWithProvedClausesIsRead(string type, string text)
    {
        var card = Row("Fixture", typeLine: type, text: text);
        _family.Read(card, text).Should().BeNull();
    }

    [Theory]
    [InlineData("Creature", "Nonbasic lands are Islands.")]
    [InlineData("Enchantment — Aura", "Enchanted land is an Island.")]
    [InlineData("Enchantment — Aura", "Enchanted land is a Mountain, Forest, and Plains.")]
    [InlineData("Enchantment — Aura", "Enchanted land is every basic land type in addition to its other types.")]
    [InlineData("Land", "Each land is a Swamp in addition to its other land types.")]
    [InlineData("Enchantment", "Lands you control are every basic land type in addition to their other types.")]
    [InlineData("Creature", "All lands are Islands in addition to their other types.")]
    public void BasicLandTypeSettingRoundTrips(string type, string text)
    {
        var card = Row("Fixture", typeLine: type, text: type.Contains("Aura", StringComparison.Ordinal) ? $"Enchant land\n{text}" : text);
        var reading = _family.Read(card, text);
        reading.Should().NotBeNull();
        _family.TryRender(reading!).Should().Be(text);
    }

    [Fact]
    public void AnIrregularPluralInTheAddedTypeUsesTheSingularSubtype()
    {
        const string text = "Other Villains you control are Heroes in addition to their other types.";
        var reading = _family.Read(Row("Fixture", typeLine: "Creature", text: text), text)!;
        _family.TryRender(reading).Should().Be(text);
        var ability = (AbilityDef.Static)_family.Define(reading)!.Value.Single();
        ability.Effect.Parts.Should().ContainSingle().Which.Should().Be(
            new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Hero])));
    }

    [Theory]
    [InlineData("Godhead of Awe", "PtFormula.Of(1, 1)")]
    [InlineData("Harmonious Archon", "!ObjectFilter.Is(CardSubtype.Archon)")]
    [InlineData("Raised by Giants", "new ObjectFilter.IsCommander()")]
    [InlineData("Hivestone", "TypeChange.Add(subtypes: [CardSubtype.Sliver])")]
    [InlineData("Kudo, King Among Bears", "PtFormula.Of(2, 2)")]
    [InlineData("Humility", "AbilityChange.RemoveAll")]
    [InlineData("Sigarda's Summons", "PtFormula.Of(4, 4)")]
    public void TheWriterUsesOneStaticAndTheSharedFilter(string name, string effect)
    {
        var written = Written(Pool(name));
        var source = DefinitionSource.Write(written);
        source.Should().Contain("ContinuousEffectDef.Of(Selector.Permanents(").And.Contain(effect);
        written.Definition.Faces[0].Abilities.OfType<AbilityDef.Static>().Should().ContainSingle();
    }

    [Theory]
    [InlineData("Harbinger of the Seas", "TypeChange.SetLandTypes(CardSubtype.Island)")]
    [InlineData("Sea's Claim", "Selector.AttachedToMatching(ObjectFilter.Is(CardType.Land))")]
    [InlineData("Leyline of the Guildpact", "ColorEffects.SetAllColors")]
    public void TheWriterUsesTheSameSelectorAndLayerOperation(string name, string operation)
    {
        DefinitionSource.Write(Written(Pool(name))).Should().Contain(operation);
    }

    [Theory]
    [InlineData("land type")]
    [InlineData("set land type")]
    [InlineData("duplicate base")]
    [InlineData("duplicate type")]
    [InlineData("counted")]
    [InlineData("power")]
    [InlineData("base power and toughness")]
    [InlineData("keyword")]
    public void TheFrameRejectsUnsupportedPartsAndDependencies(string which)
    {
        using var game = new TestGame();
        var creature = ObjectFilter.Is(CardType.Creature);
        var filter = which switch
        {
            "power" => creature & ObjectFilter.PowerAtLeast(2),
            "base power and toughness" => creature & new ObjectFilter.BaseSize(2, 2),
            "keyword" => creature & ObjectFilter.HasKeyword("Flying"),
            _ => creature,
        };
        var size = new LayerPart.PtSet(PtFormula.Of(2, 2));
        var type = new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Bear]));
        LayerPart[] parts = which switch
        {
            "duplicate base" => [size, size],
            "duplicate type" => [type, type],
            "land type" => [new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Forest]))],
            "set land type" => [new LayerPart.Type(TypeChange.SetLandTypes(CardSubtype.Forest))],
            "counted" => [new LayerPart.PtSet(PtFormula.Each(Quantity.Count(Selector.Permanents(creature))))],
            _ => [size],
        };
        var definition = CardDefinition.Artifact("Fixture", "{2}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(filter), parts)));
        var build = () => DefinitionBuild.Build(definition, game.Alice);
        build.Should().Throw<NotSupportedException>();
    }
}
