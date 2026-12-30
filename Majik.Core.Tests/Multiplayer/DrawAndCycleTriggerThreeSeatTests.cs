using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>Opponent-cast draws, cycling triggers and a shared draw, played at three seats (CR 102.2).</summary>
public sealed class DrawAndCycleTriggerThreeSeatTests
{
    private static readonly string[] Library = ["Mountain", "Mountain", "Mountain", "Mountain"];

    private static TestGame Table() => new(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));

    private static int Hand(Majik.Core.Players.Player seat) => seat.Zones.Hand.GetCards().Count();

    [Theory]
    [ThreeSeatCase("Insight", 1, OpponentWordings.AnOpponent, "Grizzly Bears", false)]
    [ThreeSeatCase("Freyalise's Charm", 1, OpponentWordings.AnOpponent, "Walking Corpse", true)]
    public async Task EachOpponentsSpellOfTheColorDrawsOnce(string name, string spell, bool pays)
    {
        using var game = Table();
        var you = game.Alice;
        game.Place(you, name);
        foreach (var caster in game.Players)
        {
            game.SetTurn(caster);
            var draws = caster == you ? 0 : 1;
            var card = game.Place(caster, spell, ZoneType.Hand);
            game.AddMana(caster, card.ManaCost);
            if (pays && caster != you)
            {
                game.AddMana(you, "GG");
                game.Script(you).QueueYesNo(true);
            }
            var before = Hand(you) - (caster == you ? 1 : 0);

            (await game.CastAsync(caster, card)).Should().BeTrue();
            await game.ResolveAsync();

            Hand(you).Should().Be(before + draws);
        }
    }

    private static async Task CycleAsync(TestGame game)
    {
        var card = game.Place(game.Alice, "Barren Moor", ZoneType.Hand);
        var cycling = card.Abilities.OfType<ActivatedAbility>()
            .Single(ability => ability.Costs.OfType<DiscardSelfCost>().Any(cost => cost.Cycling));
        game.AddMana(game.Alice, "B");
        (await game.ActivateAsync(game.Alice, cycling)).Should().BeTrue();
        await game.ResolveAsync();
    }

    [Fact]
    [ThreeSeatProof("Snare Tactician", 1, OpponentWordings.AnOpponent)]
    public async Task CyclingTapsTheThirdSeatsCreature()
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Snare Tactician");
        var bobs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var carols = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([carols]);

        await CycleAsync(game);

        Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates.Should()
            .BeEquivalentTo(new object[] { bobs, carols });
        (bobs.IsTapped, carols.IsTapped).Should().Be((false, true));
    }

    [Fact]
    [ThreeSeatProof("Drannith Stinger", 1, OpponentWordings.EachOpponent)]
    public async Task CyclingDamagesBothOpponents()
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Drannith Stinger");

        await CycleAsync(game);

        game.Players.Select(p => p.LifeTotal).Should().Equal(20, 19, 19);
    }

    [Fact]
    [ThreeSeatProof("Temple Bell", 1, OpponentWordings.EachPlayer)]
    public async Task TheBellDrawsForAllThree()
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        var bell = game.Place(game.Alice, "Temple Bell");

        (await game.ActivateAsync(game.Alice, bell.Abilities.OfType<ActivatedAbility>().Single())).Should().BeTrue();
        await game.ResolveAsync();

        game.Players.Select(Hand).Should().Equal(1, 1, 1);
    }
}
