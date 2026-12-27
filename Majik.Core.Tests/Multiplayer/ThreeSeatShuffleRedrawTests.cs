using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatShuffleRedrawTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Echo of Eons", 1, OpponentWordings.EachPlayer, "4UU", 7)]
    [ThreeSeatCase("Mnemonic Nexus", 1, OpponentWordings.EachPlayer, "3U", 0)]
    [ThreeSeatCase("Timetwister", 1, OpponentWordings.EachPlayer, "2U", 7)]
    public async Task EachPlayerShufflesAndDrawsAsPrinted(string name, string mana, int redraw)
    {
        using var game = new TestGame(carol: new());
        var buried = game.Players.Select(player =>
        {
            for (var i = 0; i < redraw; i++) game.Place(player, "Plains", ZoneType.Library);
            game.Place(player, "Island", ZoneType.Hand);
            return game.Place(player, "Forest", ZoneType.Graveyard);
        }).ToArray();
        var moves = game.Record<CardMovedEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var spell = game.Place(game.Alice, name, ZoneType.Hand);

        game.AddMana(game.Alice, mana);
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(game.Players, shuffles.Select(e => e.Player));
        Assert.Equal(game.Players.SelectMany(player => Enumerable.Repeat(player, redraw)), draws.Select(e => e.Player));
        Assert.Equal(buried, moves.Where(e => e.FromZone == ZoneType.Graveyard && e.ToZone == ZoneType.Library)
            .Select(e => e.Card));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }
}
