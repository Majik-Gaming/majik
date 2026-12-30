using System.Collections.Immutable;
using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6076 — the writer of "Equipped creature gets +a/+b." (CR 301.5, 604.3, 613.4c, 702.6): the one static
/// ability the writer has a call for, two printed numbers on the permanent the card is attached to.</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class EquippedCreatureGetsWriterTests
{
    private static AbilityDef.Static Equipped(Selector? affects = null, params LayerPart[] parts) =>
        new(ContinuousEffectDef.Of(affects ?? Selector.AttachedTo, parts.Length > 0 ? parts : [new LayerPart.PtModify(PtFormula.Of(2, 2))]));

    [Theory]
    [InlineData("+2/+2", 2, 2)]
    [InlineData("+0/+1", 0, 1)]
    [InlineData("+4/-1", 4, -1)]
    [InlineData("+1/+0", 1, 0)]
    public void ThePrintedNumbers_AreWrittenOnTheAttachedPermanent(string printed, int power, int toughness)
    {
        var row = Row("Zz Fixture Mace", "Artifact — Equipment", $"Equipped creature gets {printed}.", cost: "{1}", power: null, toughness: null);

        var card = Written(row);

        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(Equipped(parts: new LayerPart.PtModify(PtFormula.Of(power, toughness))));
        DefinitionSource.Write(card).Should().Contain($"PtFormula.Of({power}, {toughness})").And.Contain("using Majik.Core.Layers;\nusing Majik.Core.Targeting;\n");
    }

    [Fact]
    public void PlusTwoMace_IsWrittenAsItsCommittedFile()
    {
        DefinitionSource.Write(Written(Pool("+2 Mace"))).Should().Contain(
            ".WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.AttachedTo,\n            new LayerPart.PtModify(PtFormula.Of(2, 2)))))\n        .WithAbility(new EquipDef(\"{3}\"));\n");
    }

    [Fact]
    public void AnotherSelector_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Equipped(Selector.CardsIn(ZoneType.Exile))));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    [Fact]
    public void PlainSourceWritesItsUnconditionalBonus()
    {
        DefinitionSource.Write(Hand(Equipped(Selector.Source))).Should()
            .Contain("ContinuousEffectDef.Of(Selector.Source,").And.Contain("PtFormula.Of(2, 2)");
    }

    [Fact]
    public void ANonConstantPart_HasNoWriter()
    {
        var counters = new LayerPart.PtModify(PtFormula.Each(Quantity.CountersOnSource(Majik.Core.Counters.CounterType.Fellowship)));

        var write = () => DefinitionSource.Write(Hand(Equipped(parts: counters)));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AnExtraPart_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Equipped(parts: [new LayerPart.PtModify(PtFormula.Of(1, 1)), new LayerPart.PtModify(PtFormula.Of(1, 1))])));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void ExplicitZones_HaveNoWriter()
    {
        var elsewhere = Equipped() with { FunctionsIn = ImmutableHashSet.Create(ZoneType.Graveyard) };

        var write = () => DefinitionSource.Write(Hand(elsewhere));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void ACharacteristicDefiningAbility_HasNoWriter_EvenOnTheSource()
    {
        var cda = new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Source, new LayerPart.PtModify(PtFormula.Of(2, 2))), characteristicDefining: true);

        var write = () => DefinitionSource.Write(Hand(cda));

        write.Should().Throw<NotSupportedException>();
    }
}
