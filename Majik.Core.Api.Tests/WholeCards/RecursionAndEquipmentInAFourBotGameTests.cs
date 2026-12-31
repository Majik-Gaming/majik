using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class RecursionAndEquipmentInAFourBotGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsReturnTheBestCardAndEquipAUsefulBearer(bool desktop)
    {
        const int seed = 43;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, (i % 2 == 0) == desktop
                ? new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        var you = game.Alice;
        var strong = (Permanent)game.Place(you, "Craw Wurm");
        var weak = (Permanent)game.Place(you, "Grizzly Bears");
        var lowValue = game.Place(you, "Forest", ZoneType.Graveyard);
        var highValue = game.Place(you, "Shivan Dragon", ZoneType.Graveyard);
        var find = game.Place(you, "Treasured Find", ZoneType.Hand);
        var blade = (Permanent)game.Place(you, "Hookblade", ZoneType.Hand);
        game.SetTurn(you);
        game.AddMana(you, "CBGW");
        var moves = game.Record<CardMovedEvent>();
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Exile, find.Zone);
        Assert.Contains(moves, move => move.Card == highValue && move.ToZone == ZoneType.Hand);
        Assert.Equal(ZoneType.Graveyard, lowValue.Zone);
        Assert.Same(strong, blade.AttachedTo);
        Assert.Empty(weak.Attachments);
        Assert.True(strong.HasEffectiveKeyword("Flying"));

        var result = await game.PlayOnAsync(you, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
