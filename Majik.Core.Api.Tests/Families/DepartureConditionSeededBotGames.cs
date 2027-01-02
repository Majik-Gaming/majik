using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("both bots cast and use the departure rewards in complete seeded games")]
public sealed class DepartureConditionSeededBotGames
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData("Basri's Lieutenant", "3W", 413, true, 4)]
    [InlineData("Blowfly Infestation", "2B", 517, false, 4)]
    [InlineData("Promising Duskmage", "2B", 619, true, 4)]
    [InlineData("Basri's Lieutenant", "3W", 713, false, 2)]
    [InlineData("Blowfly Infestation", "2B", 817, true, 2)]
    [InlineData("Promising Duskmage", "2B", 919, false, 2)]
    [InlineData("Sphinx of False Conclusions", "2UU", 1021, true, 4)]
    [InlineData("Sphinx of False Conclusions", "2UU", 1123, false, 2)]
    [InlineData("Vaultborn Tyrant", "5GG", 1229, true, 2)]
    [InlineData("Vaultborn Tyrant", "5GG", 1231, false, 4)]
    public async Task TheBotCastsAndUsesItsDepartureCard(string name, string mana, int seed, bool clientCasts, int seats)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"]);
        var foe = new TestSeat(Deck: ["Forest", "Forest"]);
        using var game = new TestGame(seat, foe, seats == 4 ? foe : null, seed, dave: seats == 4 ? foe : null, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == clientCasts
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
        }

        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var ally = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Hill Giant");
        var enemy = (Permanent)game.Place(game.Bob, "Memnite");
        var combatant = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var enemySurvivor = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, mana);
        var casts = game.Record<SpellCastEvent>();

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);
        Assert.Contains(casts, cast => cast.Spell.Card == card);
        switch (name)
        {
            case "Basri's Lieutenant":
                var marked = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(),
                    permanent => permanent.Counters.Count(CounterType.PlusOnePlusOne) > 0);
                Assert.True(game.Services.Triggers.WatchedDeparture(marked, game.Alice).Points > 0);
                DiesDrawProof.Kill(game, marked);
                await game.ResolveAsync().WaitAsync(HangGuard.Bound);
                Assert.Contains(game.Alice.Zones.Battlefield.CardsView, permanent => permanent.Name == "Knight Token");
                break;
            case "Blowfly Infestation":
                combatant.Counters.Add(CounterType.MinusOneMinusOne, 1);
                Assert.True(game.Services.Triggers.WatchedDeparture(combatant, game.Alice).Points > 0);
                DiesDrawProof.Kill(game, combatant);
                await game.ResolveAsync().WaitAsync(HangGuard.Bound);
                Assert.Equal(ZoneType.Graveyard, enemy.Zone);
                Assert.Equal(1, enemySurvivor.Counters.Count(CounterType.MinusOneMinusOne));
                Assert.Equal(0, ally.Counters.Count(CounterType.MinusOneMinusOne));
                break;
            case "Promising Duskmage":
                Assert.Equal(0, game.Services.Triggers.WatchedDeparture(card, game.Alice).Points);
                card.Counters.Add(CounterType.PlusOnePlusOne, 1);
                var count = game.Alice.Zones.Library.Count;
                Assert.True(game.Services.Triggers.WatchedDeparture(card, game.Alice).Points > 0);
                DiesDrawProof.Kill(game, card);
                await game.ResolveAsync().WaitAsync(HangGuard.Bound);
                Assert.Equal(count - 1, game.Alice.Zones.Library.Count);
                break;
            case "Sphinx of False Conclusions" or "Vaultborn Tyrant":
                Assert.True(game.Services.Triggers.WatchedDeparture(card, game.Alice).Points > 0);
                DiesDrawProof.Kill(game, card);
                await game.ResolveAsync().WaitAsync(HangGuard.Bound);
                var token = Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(),
                    permanent => permanent.IsToken && permanent.Name == card.Name);
                Assert.Equal(0, game.Services.Triggers.WatchedDeparture(token, game.Alice).Points);
                DiesDrawProof.Kill(game, token);
                await game.ResolveAsync().WaitAsync(HangGuard.Bound);
                Assert.DoesNotContain(game.Alice.Zones.Battlefield.CardsView, permanent => permanent.Name == card.Name);
                break;
        }

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 20).WaitAsync(HangGuard.Bound);
        Assert.NotNull(result.Winner);
        Assert.Equal(seats, result.Standing.Rows.Count);
        Assert.Equal(0, game.Services.Decisions.FallbacksTaken);
        Assert.Equal(0, game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }
}
