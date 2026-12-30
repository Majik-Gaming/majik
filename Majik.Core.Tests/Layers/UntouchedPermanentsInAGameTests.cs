using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Layers;

/// <summary>A pass skips the layers only for a permanent that no effect reaches in any of them (CR 613.1, 613.6, 613.8a).</summary>
[Trait("Category", "LayerEngine")]
public sealed class UntouchedPermanentsInAGameTests
{
    [Fact]
    public void Rule613_8a_ATypeEffectBringsAnArtifactIntoALaterFilter()
    {
        using var game = new TestGame();
        var stone = (Permanent)game.Place(game.Alice, "Mind Stone");
        var bear = (Creature)game.Place(game.Bob, "Grizzly Bears");
        game.Enter(game.Alice, "Glorious Anthem");
        CurrentCharacteristics.HasType(stone, CardType.Creature).Should().BeFalse();

        // March of the Machines' printed animation; the card itself is refused so far.
        var artifacts = ObjectFilter.Is(CardType.Artifact);
        var march = (Permanent)game.Enter(game.Bob, "Wall of Stone");
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
            Selector.Permanents(artifacts & !ObjectFilter.Is(CardType.Creature)),
            new LayerPart.Type(TypeChange.Add(types: [CardType.Creature]))), Layer.Type, march));
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
            Selector.Permanents(artifacts), new LayerPart.PtSet(new PtFormula(2, 2))), Layer.PT_SetBase, march));

        CurrentCharacteristics.HasType(stone, CardType.Creature).Should().BeTrue();
        (stone.GetEffectivePower(), stone.GetEffectiveToughness()).Should().Be((3, 3));
        (bear.GetPower(), bear.GetToughness()).Should().Be((2, 2));

        game.Leave(march, ZoneType.Graveyard);
        CurrentCharacteristics.HasType(stone, CardType.Creature).Should().BeFalse();
    }

    [Fact]
    public void Rule613_4c_AFilterThatAsksForPowerPicksOnlyTheStrongCreature()
    {
        using var game = new TestGame();
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        var giant = (Creature)game.Place(game.Bob, "Hill Giant");
        (giant.GetPower(), giant.GetToughness()).Should().Be((3, 3));

        var source = (Permanent)game.Enter(game.Alice, "Mind Stone");
        game.Services.Effects.Register(new DefinedStaticEffect(ContinuousEffectDef.Of(
            Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(3)),
            new LayerPart.PtModify(new PtFormula(0, 2))), Layer.PT_Modify, source));

        (bear.GetPower(), bear.GetToughness()).Should().Be((2, 2));
        (giant.GetPower(), giant.GetToughness()).Should().Be((3, 5));

        game.Leave(source, ZoneType.Graveyard);
        (giant.GetPower(), giant.GetToughness()).Should().Be((3, 3));
    }

    [Fact]
    public void Rule611_3a_AnEffectOfThePermanentItselfStartsAndEndsWithItsCondition()
    {
        using var game = new TestGame();
        var channeler = (Creature)game.Place(game.Alice, "Magmatic Channeler");
        var bear = (Creature)game.Place(game.Alice, "Grizzly Bears");
        foreach (var name in new[] { "Shock", "Opt", "Lightning Bolt" }) game.Place(game.Alice, name, ZoneType.Graveyard);
        (channeler.GetPower(), channeler.GetToughness()).Should().Be((1, 3));

        var fourth = game.Place(game.Alice, "Counterspell", ZoneType.Hand);
        game.Services.Zones.MoveCard(fourth, ZoneType.Hand, ZoneType.Graveyard);
        (channeler.GetPower(), channeler.GetToughness()).Should().Be((4, 4));
        (bear.GetPower(), bear.GetToughness()).Should().Be((2, 2));

        game.Services.Zones.MoveCard(fourth, ZoneType.Graveyard, ZoneType.Exile);
        (channeler.GetPower(), channeler.GetToughness()).Should().Be((1, 3));
    }
}
