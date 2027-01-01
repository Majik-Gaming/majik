using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Which objects a resolving form reaches, with which number, and what they keep beside it.</summary>
public sealed partial class ResolvingBaseSizeInAGameTests
{
    // CR 707.10: the copy has the announced X, and its controller's creatures are the group (CR 109.5).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfBiomassMutationKeepsTheAnnouncedX(int seats)
    {
        using var game = Table.New(deck: [], atLeast: seats);
        game.SetTurn(game.Alice);
        var ally = (Permanent)game.Place(game.Alice, "Hill Giant");
        var enemy = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var spell = game.Place(game.Alice, "Biomass Mutation", ZoneType.Hand);
        game.AddMana(game.Alice, "5GG");
        game.Script(game.Alice).QueueX(5);
        Assert.True(await game.CastAsync(game.Alice, spell));
        var twin = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        Assert.True(await game.CastAsync(game.Bob, twin, game.Services.Stack.Top!));
        await game.ResolveAsync();

        Assert.Equal((5, 5), SizeOf(ally));
        Assert.Equal((5, 5), SizeOf(enemy));
    }

    // CR 702.26d, 608.2b, 611.2c: a phased-out target is illegal, and a phased-out creature is in no group.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APhasedOutCreatureIsReachedByNeitherATargetNorAGroup(int seats)
    {
        using var game = Table.New(deck: ["Island", "Island", "Island"], atLeast: seats);
        game.SetTurn(game.Alice);
        game.Services.Effects.CurrentTurnNumber = 1;
        var away = (Permanent)game.Place(game.Bob, "Hill Giant");
        var here = (Permanent)game.Place(game.Bob, "Hill Giant");
        var shrink = game.Place(game.Alice, "Diminish", ZoneType.Hand);
        var slip = game.Place(game.Alice, "Slip Out the Back", ZoneType.Hand);
        game.AddMana(game.Alice, "UU");
        Assert.True(await game.CastAsync(game.Alice, shrink, away));
        Assert.True(await game.CastAsync(game.Alice, slip, away));
        await game.ResolveAsync();
        Assert.False(away.IsPresentOnBattlefield);

        await Cast(game, "Mass Diminish", "1U", game.Bob);
        await game.RunTurnAsync(game.Alice, 1);
        await game.RunTurnAsync(game.Bob, 2);

        Assert.Equal((4, 4), SizeOf(away));
        Assert.Equal((1, 1), SizeOf(here));
    }

    // CR 611.2a, 500.7: an extra turn of another player doesn't end it. An extra turn of its controller does, as it begins.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MassDiminishLastsThroughAnotherPlayersExtraTurn(int seats)
    {
        using var game = Table.New(deck: [.. Enumerable.Repeat("Island", 12)], atLeast: seats);
        game.SetTurn(game.Alice);
        var giant = (Permanent)game.Place(game.Bob, "Hill Giant");
        await Cast(game, "Mass Diminish", "1U", game.Bob);
        game.Services.ExtraTurns.EnqueueExtraTurn(game.Bob);
        var seen = new List<(string Player, int Power)>();
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.Untap) seen.Add((step.Player.Name, giant.GetEffectivePower()));
        });

        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: seats + 2);

        (string, int)[] expected = [(game.Bob.Name, 1), .. game.Players.Skip(1).Select(player => (player.Name, 1)), (game.Alice.Name, 3)];
        Assert.Equal(expected, seen);
    }

    // CR 205.1b, 301.5c: "artifact creature" keeps the other types and subtypes, and an Equipment that became a creature
    // is attached to nothing. CR 613.7: of two colors the later one stands.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnArtifactCreatureKeepsItsSubtypesAndAFormReplacesAnEarlierColor(int seats)
    {
        using var game = Table.New(deck: ["Island", "Island", "Island", "Island"], atLeast: seats);
        game.SetTurn(game.Alice);
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var axe = (Permanent)game.Place(game.Alice, "Bonesplitter");
        game.AddMana(game.Alice, "1");
        Assert.True(await game.ActivateAsync(game.Alice, axe.Abilities.OfType<ActivatedAbility>().Single(), bear));
        await game.ResolveAsync();
        Assert.Equal((4, 2), SizeOf(bear));

        await Cast(game, "Relic's Roar", "U", axe);
        Assert.Equal((2, 2), SizeOf(bear));
        Assert.Equal((4, 3), SizeOf(axe));
        Assert.Equal([CardSubtype.Dinosaur, CardSubtype.Equipment], CurrentCharacteristics.Subtypes(axe).OrderBy(type => type.ToString()));
        Assert.Empty(CurrentCharacteristics.Colors(axe));

        // "In addition to its other types" keeps the creature type that "becomes a Dinosaur" alone would replace.
        var giant = (Permanent)game.Place(game.Alice, "Hill Giant");
        await Cast(game, "Relic's Roar", "U", giant);
        Assert.Equal([CardSubtype.Dinosaur, CardSubtype.Giant], CurrentCharacteristics.Subtypes(giant).OrderBy(type => type.ToString()));
        Assert.True(CurrentCharacteristics.HasType(giant, CardType.Artifact));

        var copter = (Permanent)game.Place(game.Alice, "Smuggler's Copter");
        await Cast(game, "Suit Up", "2U", copter);
        Assert.Equal((4, 5), SizeOf(copter));
        Assert.Equal([CardSubtype.Vehicle], CurrentCharacteristics.Subtypes(copter));
        Assert.True(CurrentCharacteristics.HasType(copter, CardType.Creature));
        Assert.True(CombatAbilities.HasKeyword(copter, "Flying"));

        await Cast(game, "Crimson Wisps", "R", bear);
        Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(bear));
        await Cast(game, "Gift of Tusks", "U", bear);
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(bear));
        Assert.Equal([CardSubtype.Elephant], CurrentCharacteristics.Subtypes(bear));
        Assert.False(CombatAbilities.HasKeyword(bear, "Haste"));
        await Cast(game, "Crimson Wisps", "R", bear);
        Assert.Equal([ManaColor.Red], CurrentCharacteristics.Colors(bear));
        Assert.True(CombatAbilities.HasKeyword(bear, "Haste"));

        await game.RunTurnAsync(game.Alice, 1);
        Assert.False(CurrentCharacteristics.HasType(copter, CardType.Creature));
        Assert.Equal([CardSubtype.Equipment], CurrentCharacteristics.Subtypes(axe));
        Assert.Equal([ManaColor.Green], CurrentCharacteristics.Colors(bear));
        Assert.Equal([CardSubtype.Bear], CurrentCharacteristics.Subtypes(bear));
    }

    private static (int Power, int Toughness) SizeOf(Permanent creature) =>
        (creature.GetEffectivePower(), creature.GetEffectiveToughness());

    private static async Task Cast(TestGame game, string name, string mana, object target)
    {
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, card, target));
        await game.ResolveAsync();
    }
}
