using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A game in which the engine's bot pays a keyword's price, from the hand, with a card of the hand or from the
/// graveyard, is recorded and played again to the same game.</summary>
[OwnCardRows("each card is cast by a bot for its keyword's price and the recorded game is played again")]
public sealed class PaidPriceReplayInAGameTests
{
    [Theory]
    [InlineData("Mulldrifter", AlternativePriceKeyword.Evoke, ZoneType.Hand, "Island", "Wastes", "Wastes")]
    [InlineData("Mardu Scout", AlternativePriceKeyword.Dash, ZoneType.Hand, "Mountain", "Wastes")]
    [InlineData("Plasma Jockey", AlternativePriceKeyword.Blitz, ZoneType.Hand, "Mountain", "Wastes", "Wastes")]
    [InlineData("Sinister Cryologist", AlternativePriceKeyword.Warp, ZoneType.Hand, "Island")]
    [InlineData("Grief", AlternativePriceKeyword.Evoke, ZoneType.Hand)]
    [InlineData("Tenacious Underdog", AlternativePriceKeyword.Blitz, ZoneType.Graveyard, "Swamp", "Swamp", "Wastes", "Wastes")]
    [InlineData("Timeline Culler", AlternativePriceKeyword.Warp, ZoneType.Graveyard, "Swamp")]
    public async Task ARecordedGame_IsPlayedAgainToTheSameGame(
        string name, AlternativePriceKeyword price, ZoneType from, params string[] lands)
    {
        var script = new List<BotDecisionRecord>();
        var paid = new List<AlternativePriceKeyword?>();
        string recorded;
        using (DeterministicIdScope.Push(new DeterministicIdSource(7604)))
        {
            using var live = Arranged();
            live.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move is { ToZone: ZoneType.Battlefield, Card: Permanent entrant } && entrant.Name == name) paid.Add(entrant.PricePaid);
            });
            live.SetAgent(live.Alice, new RecordingPlayerAgent(
                new HeuristicBotAgent(AlternativeCostProbeRegistry.CreateDefault()),
                record => { script.Add(record); return Task.CompletedTask; }));
            await live.PlayOnAsync(live.Alice, turn: 1, lastTurn: 4);
            recorded = Fingerprint(live);
        }
        Assert.Contains(price, paid);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(7604));
        using var again = Arranged();
        var reader = new ScriptedPlayerAgent(script);
        again.SetAgent(again.Alice, reader);
        await again.PlayOnAsync(again.Alice, turn: 1, lastTurn: 4);

        Assert.Equal(script.Count, reader.Consumed);
        Assert.Equal(recorded, Fingerprint(again));

        TestGame Arranged()
        {
            var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Island", 12)]);
            var game = new TestGame(alice: seat, bob: seat);
            foreach (var land in lands) game.Place(game.Alice, land);
            game.Place(game.Bob, "Grizzly Bears");
            game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
            game.Place(game.Alice, name, from);
            if (name == "Grief") game.Place(game.Alice, "Walking Corpse", ZoneType.Hand);
            return game;
        }
    }

    private static string Fingerprint(TestGame game) => StateFingerprint.Of(
        game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);
}
