using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class EquipmentInAFourBotGameTests
{
    [Fact]
    public async Task BothBotsCastEquipmentAndUseItsCreature()
    {
        const int seed = 73;
        var seat = new TestSeat(Deck: Enumerable.Repeat("Mountain", 9).ToArray());
        using var game = new TestGame(seat, seat, seat, seed, dave: seat, playersGame: true);
        for (var i = 0; i < game.Players.Count; ++i)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        var equipment = new[]
        {
            game.Place(game.Alice, "Ancestral Blade", ZoneType.Hand),
            game.Place(game.Bob, "Dwarven Hammer", ZoneType.Hand),
            game.Place(game.Carol, "Barbed Batterfist", ZoneType.Hand),
        };
        foreach (var card in equipment)
            for (var i = 0; i < 5; ++i)
                game.Place(card.Owner!, card == equipment[0] ? "Plains" : "Mountain");
        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<CardMovedEvent>();
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 30).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.All(equipment, card => Assert.Contains(casts, cast => cast.Spell.Card == card));
        foreach (var subtype in new[] { CardSubtype.Soldier, CardSubtype.Dwarf, CardSubtype.Rebel })
            Assert.Contains(moves, move => move.ToZone == ZoneType.Battlefield
                && move.Card is Permanent { IsToken: true } token && token.HasSubtype(subtype));
    }
}
