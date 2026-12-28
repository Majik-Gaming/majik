using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>CR 614.12. Which board the conditions of an entry read: replacements are considered before the permanent is there,
/// so it is no part of a count, but every effect that exists and would apply to it does.</summary>
public sealed partial class EntrantOwnStaticsInAGameTests
{
    private static readonly ObjectFilter ThreeArtifacts =
        new ObjectFilter.YouControlSeveral(3, ObjectFilter.Is(CardType.Artifact));

    [Theory]
    [InlineData(2, 2, 0)]
    [InlineData(2, 3, 1)]
    [InlineData(4, 2, 0)]
    [InlineData(4, 3, 1)]
    public async Task AnEntrantIsNoPartOfTheCountItsOwnConditionMakes(int seats, int artifacts, int counters)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.Place(game.Alice, Grumgully);
        for (var i = 0; i < artifacts; i++) game.Place(game.Alice, "Sol Ring");

        var entrant = (Permanent)await game.EnterAsync(game.Alice, DefinitionBuild.Build(Animator(ThreeArtifacts), game.Alice));

        entrant.IsEffectivelyCreature().Should().BeTrue("it counts once it is there");
        entrant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public async Task AnEntrantIsNoPartOfTheCountOfAnEffectAlreadyThereWhichStillAppliesToIt(int rings, int counters)
    {
        using var game = new TestGame();
        game.Place(game.Alice, Grumgully);
        for (var i = 0; i < rings; i++) game.Place(game.Alice, "Sol Ring");
        await game.EnterAsync(game.Alice, DefinitionBuild.Build(Animator(ThreeArtifacts, group: true), game.Alice));

        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Mind Stone");

        entrant.IsEffectivelyCreature().Should().BeTrue();
        entrant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(counters);
    }

    [Fact]
    public async Task WhatItsOwnStaticWouldMakeOfAnotherPermanentDoesNotCountYet()
    {
        using var game = new TestGame();
        game.Place(game.Bob, Grumgully);
        var ring = (Permanent)game.Place(game.Bob, "Sol Ring");
        ring.Tap();
        // One static makes tapped artifacts creatures: the Ring, not the untapped entrant. The other asks for another artifact creature.
        var both = Animator(ObjectFilter.Tapped, group: true).Faces[0].Abilities
            .Concat(Animator(new ObjectFilter.YouControlOne(
                ObjectFilter.Is(CardType.Artifact) & ObjectFilter.Is(CardType.Creature) & ObjectFilter.Other)).Faces[0].Abilities);
        var builder = CardDefinition.Artifact("Entry Pair Fixture", "{2}");
        foreach (var ability in both) builder = builder.WithAbility(ability);

        var entrant = (Permanent)await game.EnterAsync(game.Bob, DefinitionBuild.Build(builder.Build(), game.Bob));

        ring.IsEffectivelyCreature().Should().BeTrue();
        entrant.IsEffectivelyCreature().Should().BeTrue();
        entrant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }

    [Fact]
    public async Task AnEffectAlreadyThereAppliesToTheTypeItsOwnStaticGivesIt()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Grumgully);
        var forests = CardDefinition.Enchantment("Entry Forest Animation Fixture", "{2}")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardSubtype.Forest)),
                new LayerPart.Type(TypeChange.Add(types: [CardType.Creature])), new LayerPart.PtSet(PtFormula.Of(1, 1))))).Build();
        await game.EnterAsync(game.Alice, DefinitionBuild.Build(forests, game.Alice));
        var land = CardDefinition.Land("Entry Forest Fixture")
            .WithAbility(new AbilityDef.Static(ContinuousEffectDef.Of(Selector.Permanents(ObjectFilter.Is(CardType.Land)),
                new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Forest]))))).Build();

        var entrant = (Permanent)await game.EnterAsync(game.Alice, DefinitionBuild.Build(land, game.Alice));

        entrant.IsEffectivelyCreature().Should().BeTrue();
        entrant.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(1);
    }
}
