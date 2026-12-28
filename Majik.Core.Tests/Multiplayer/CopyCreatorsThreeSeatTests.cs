using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CopyCreatorsThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Fractured Identity", 1, OpponentWordings.EachPlayer)]
    public async Task AnyOfTheThreeSeatsCanBeTheOneWhoGetsNoCopy()
    {
        for (var excluded = 0; excluded < 3; excluded++)
        {
            using var game = new TestGame(carol: new());
            var priorController = game.Players[excluded];
            var original = game.Place(priorController, "Grizzly Bears");
            var card = game.Place(game.Alice, "Fractured Identity", ZoneType.Hand);
            var events = game.Record<CardMovedEvent>();
            game.AddMana(game.Alice, "3WU");

            Assert.True(await game.CastAsync(game.Alice, card, original));
            await game.ResolveAsync();

            Assert.Equal(ZoneType.Exile, original.Zone);
            var entries = events.Where(move => move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true }).ToArray();
            Assert.Equal(game.Players.Where(player => player != priorController), entries.Select(move => move.Card.Controller));
            Assert.NotNull(Assert.Single(entries.Select(move => move.Simultaneous).Distinct()));
        }
    }
}
