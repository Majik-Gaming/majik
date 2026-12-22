using FluentAssertions;
using Majik.Core.Counters;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Majik.Core.Cards;

namespace Majik.Bot.Tests;

/// <summary>CR 115.1a, 601.2c — a bot that casts a +1/+1 counter spell gives the counters to its own creatures.</summary>
[Trait("NotAGuard", "plays its own games")]
public sealed class BotsAndCounterSpellsTests
{
    [Theory]
    [InlineData("heuristic", "Gird for Battle")]
    [InlineData("heuristic", "Basri's Solidarity")]
    public async Task ABot_PutsTheCountersOnItsOwnCreatures(string strategy, string name)
    {
        var seat = new TestSeat(Deck: ["Plains", "Plains", "Plains", "Plains"]);
        using var game = new TestGame(seat, seat);
        var mine = new[] { game.Place(game.Alice, "Grizzly Bears"), game.Place(game.Alice, "Grizzly Bears") };
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        game.Place(game.Alice, "Plains");
        game.Place(game.Alice, "Plains");
        game.SetTurn(game.Alice, StepStateType.PreCombatMain, turn: 3);
        foreach (var player in game.Players) game.SetAgent(player, BotSeat.Create(player, "Default", 1, strategy));

        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard, "the bot cast it");
        // "Up to two" lets a bot take fewer; what it gives, it gives to its own.
        mine.Cast<Permanent>().Should().Contain(bear => bear.Counters.Count(CounterType.PlusOnePlusOne) == 1);
        theirs.Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
    }
}
