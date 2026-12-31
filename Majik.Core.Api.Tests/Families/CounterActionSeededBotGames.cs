using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("both bots use the new counter actions in complete four-seat games")]
public sealed class CounterActionSeededBotGames
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Cached Defenses", "2G", 413, true)]
    [InlineData("Dusyut Earthcarver", "5G", 517, false)]
    [InlineData("Boggart Mischief", "2B", 619, true)]
    public async Task ASeededGameFinishesAfterTheCounterAction(string name, string mana, int seed, bool clientCasts)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"]);
        var opponent = new TestSeat(Deck: ["Forest", "Forest"]);
        using var game = new TestGame(seat, opponent, opponent, seed, dave: opponent, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == clientCasts
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
        }

        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var ally = game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Hill Giant");
        game.AddMana(game.Alice, mana);
        var casts = game.Record<SpellCastEvent>();
        var counters = game.Record<CounterAddedEvent>();

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Contains(casts, cast => cast.Spell.Card == card);
        switch (name)
        {
            case "Cached Defenses":
                Assert.Contains(counters, counter => counter.Target == ally
                    && counter.CounterType == CounterType.PlusOnePlusOne && counter.Amount == 3);
                break;
            case "Dusyut Earthcarver":
                Assert.True(counters.Any(counter => counter.Target == card
                        && counter.CounterType == CounterType.PlusOnePlusOne && counter.Amount == 3)
                    || game.Alice.Zones.Battlefield.GetCards().Any(permanent => permanent.Name == "Spirit Token"));
                break;
            case "Boggart Mischief":
                Assert.Contains(counters, counter => counter.Controller == game.Alice
                    && counter.CounterType == CounterType.MinusOneMinusOne && counter.Amount == 1);
                break;
        }

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 20).WaitAsync(HangGuard.Bound);
        Assert.Same(game.Alice, result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Equal(0, game.Services.Decisions.FallbacksTaken);
        Assert.Equal(0, game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }
}
