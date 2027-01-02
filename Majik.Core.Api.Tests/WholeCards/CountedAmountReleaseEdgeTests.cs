using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>What the counted amounts read at the edges: copied and hidden mana values, a board that changes with the
/// first instruction, players who can't gain life or have left, and an object that is gone.</summary>
public sealed class CountedAmountReleaseEdgeTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheGreatestManaValueReadsCopiedAndFaceDownPermanents(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        Assert.Equal(0, await Drawn(game, "Rush of Knowledge", "4U"));

        var giant = game.Place(you, "Hill Giant");
        await ScenarioKit.Cast(game, foe, "Reality Shift", "1U", giant);
        await game.ResolveAsync();
        Assert.Single(you.Zones.Battlefield.CardsView);
        Assert.Equal(0, await Drawn(game, "Rush of Knowledge", "4U")); // CR 708.2a: it has no mana cost.

        giant = game.Place(you, "Hill Giant");
        await ScenarioKit.Cast(game, you, "Cackling Counterpart", "1UU", giant);
        await game.ResolveAsync();
        game.Leave(giant, ZoneType.Exile);
        Assert.Equal(4, await Drawn(game, "Rush of Knowledge", "4U")); // CR 707.2: the token copies the mana cost.
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KarnsHybridCostCountsTenForEveryGroup(int seats)
    {
        foreach (var (name, mana) in new[]
                 { ("Rush of Knowledge", "4U"), ("One with the Machine", "3U"), ("Traverse Eternity", "2UU") })
        {
            using var game = CountedAmountReleaseSpellTests.NewGame(seats);
            game.Place(game.Alice, "Karn, Gilded Guardian");
            Assert.Equal(10, await Drawn(game, name, mana)); // CR 202.3f: each {2/W} counts its larger part.
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TidyConclusionCountsTheArtifactItsDestructionReturns(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        var exiled = game.Place(you, "Ornithopter");
        game.Place(you, "Sol Ring");
        game.Script(foe).QueueTargets([exiled]);
        var warden = await game.EnterAsync(foe, "Fairgrounds Warden");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, exiled.Zone);

        await ScenarioKit.Cast(game, you, "Tidy Conclusion", "3BB", warden);
        await game.ResolveAsync();
        Assert.Equal(22, you.LifeTotal);

        var indestructible = game.Place(you, "Darksteel Myr");
        await ScenarioKit.Cast(game, you, "Tidy Conclusion", "3BB", indestructible);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, indestructible.Zone);
        Assert.Equal(25, you.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APlayerWhoCannotGainLifeStillMakesTheOthersLoseIt(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(foe, "Giant Cindermaw");
        await ScenarioKit.Cast(game, you, "Congregate", "3W", you);
        await game.ResolveAsync();
        await game.EnterAsync(you, "Shimmercreep");
        await game.ResolveAsync();
        Assert.Equal(20, you.LifeTotal);
        Assert.All(game.Players.Skip(1), player => Assert.Equal(19, player.LifeTotal));
    }

    [Fact]
    public async Task TheShepherdTakesTheLastLifeOfEveryPlayerTogether()
    {
        var seat = new TestSeat(Life: 2, Deck: ScenarioKit.Library);
        using var game = new TestGame(seat, seat, seat, dave: seat, playersGame: true);
        var shepherd = (Permanent)game.Place(game.Alice, "Shepherd of Rot");
        shepherd.ClearSummoningSickness();
        game.Place(game.Bob, "Walking Corpse");

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(shepherd.Abilities.OfType<IActivatedAbility>())));
        await game.ResolveAsync();

        Assert.All(game.Players, player => Assert.True(player.HasLost)); // CR 104.4a, 704.3
    }

    [Fact]
    public async Task ATargetedOpponentWhoLeavesTakesTheLossWithThem()
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(4);
        var you = game.Alice;
        var foe = game.Players[^1];
        var guest = game.Place(you, "Rapacious Guest");
        game.Place(foe, "Hill Giant");
        game.Script(you).QueueTargets([foe]);
        game.Leave(guest, ZoneType.Exile);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            foe.LoseLife(20);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        Assert.True(foe.HasLost);

        game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, you, "Congregate", "3W", game.Carol);
        await game.ResolveAsync();
        Assert.Equal([20, 20, 22], game.Players.Take(3).Select(player => player.LifeTotal)); // CR 800.4a
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task JawsReadsTheLastBodyAndANegativePower(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        game.Place(you, "Jaws of Defeat");
        foreach (var (power, toughness, leaves, life) in new[] { (1, 9, true, 12), (-1, 2, false, 9), (3, 3, false, 9) })
        {
            game.Script(you).QueueTargets([foe]);
            var entrant = (Permanent)await game.EnterAsync(you, "Grizzly Bears");
            game.Services.Effects.Register(PtEffects.BecomesPt(entrant, power, toughness));
            if (leaves) game.Leave(entrant, ZoneType.Exile);
            await game.ResolveAsync();
            Assert.Equal(life, foe.LifeTotal); // CR 107.1b, 608.2h
        }
        Assert.Equal(20, you.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfUnionCountsTheHandOfItsOwnController(int seats)
    {
        using var game = CountedAmountReleaseSpellTests.NewGame(seats);
        var you = game.Alice;
        var foe = game.Players[^1];
        for (var i = 0; i < 3; i++) game.Place(foe, "Island", ZoneType.Hand);
        await ScenarioKit.Cast(game, you, "Union of the Third Path", "2W");
        await ScenarioKit.CopyAndResolve(game, foe, []);
        Assert.Equal(21, you.LifeTotal);
        Assert.Equal(24, foe.LifeTotal);
    }

    private static async Task<int> Drawn(TestGame game, string name, string mana)
    {
        var draws = game.Record<CardDrawnEvent>();
        await ScenarioKit.Cast(game, game.Alice, name, mana);
        await game.ResolveAsync();
        return draws.Count(draw => draw.Player == game.Alice);
    }
}
