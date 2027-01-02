using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionLifeResultsInAGameTests
{
    [Theory]
    [InlineData("Blood Tithe", "Agent of Masks", 193)]
    [InlineData("Agent of Masks", "Blood Tithe", 197)]
    public async Task BothBotsCastDrainsInASeededFourSeatGame(string first, string second, int seed)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Wastes", 12).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, i % 2 == 0
                ? BotSeat.Create(seat, "Default", seed + i, "heuristic")
                : new HeuristicBotAgent(new RuntimeExileCastAltCostProbe()));
        }
        var firstCard = game.Place(game.Alice, first, ZoneType.Hand);
        var secondCard = game.Place(game.Bob, second, ZoneType.Hand);
        foreach (var seat in game.Players.Take(2))
        {
            for (var land = 0; land < 4; land++) game.Place(seat, "Swamp");
            game.Place(seat, "Plains");
            game.Place(seat, "Grizzly Bears");
        }
        var casts = game.Record<SpellCastEvent>();
        var changes = game.Record<LifeChangedEvent>();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Contains(casts, cast => cast.Spell.Card == firstCard);
        Assert.Contains(casts, cast => cast.Spell.Card == secondCard);
        Assert.Contains(changes, change => change.Player == game.Alice && change.NewLife > change.PreviousLife);
        Assert.Contains(changes, change => change.Player == game.Bob && change.NewLife > change.PreviousLife);
    }
}
