using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("seeded games cast the cards with both bots and use the sacrificed creature's power")]
public sealed class ObjectTokenBatchBotGames
{
    [Theory]
    [InlineData("Carrion", 405, true)]
    [InlineData("Carrion", 931, false)]
    [InlineData("Ghoulcaller Gisa", 192, true)]
    [InlineData("Ghoulcaller Gisa", 567, false)]
    public async Task ASeededFourSeatGameCastsTheCard(string name, int seed, bool shippedCasts)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Swamp", 5)]);
        using var game = new TestGame(Seat(), Seat(), Seat(), seed, dave: Seat(), playersGame: true);
        for (var index = 0; index < game.Players.Count; index++)
        {
            var player = game.Players[index];
            game.SetAgent(player, (index % 2 == 0) == shippedCasts
                ? BotSeat.Create(player, "Default", seed + index, "heuristic")
                : new HeuristicBotAgent());
            if (player != game.Alice) game.Place(player, "Grizzly Bears");
        }

        for (var land = 0; land < 5; land++) game.Place(game.Alice, "Swamp");
        var fodder = (Permanent)game.Place(game.Alice, "Llanowar Elves");
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(fodder, 5, 0));
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<CardMovedEvent>();

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 30).WaitAsync(HangGuard.Bound);

        Assert.Contains(casts, cast => cast.Spell.Card == card);
        if (name == "Carrion")
            Assert.Equal(24, moves.Count(move => move.ToZone == ZoneType.Battlefield
                && move.ArrivedCard is Permanent { IsToken: true, Name: "Insect Token" }));
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Equal(0, game.Services.Decisions.FallbacksTaken);
        Assert.Equal(0, game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }
}
