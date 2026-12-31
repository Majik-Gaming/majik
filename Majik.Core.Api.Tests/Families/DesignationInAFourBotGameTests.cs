using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DesignationInAFourBotGameTests
{
    [Theory]
    [InlineData("Clandestine Meddler", "2B", 173, false)]
    [InlineData("Incriminating Impetus", "2R", 181, true)]
    public async Task ASeededGameFinishesAfterTheBotCastsAndDesignates(string name, string mana, int seed, bool desktop)
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"]);
        var opponent = new TestSeat(Deck: ["Forest", "Forest"]);
        using var game = new TestGame(seat, opponent, opponent, seed, dave: opponent, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == desktop
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, PrioritySearchEnabled: false))
                : new HeuristicBotAgent());
        }

        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var ally = (Permanent)game.Place(game.Alice, "Colossal Dreadmaw");
        var foe = (Permanent)game.Place(game.Bob, "Hill Giant");
        game.AddMana(game.Alice, mana);
        var casts = game.Record<SpellCastEvent>();

        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Contains(casts, cast => cast.Spell.Card == card);
        Assert.Equal(name == "Clandestine Meddler", ally.IsSuspected);
        Assert.Equal(name == "Incriminating Impetus", foe.IsSuspected);
        Assert.Equal(name != "Clandestine Meddler", game.Game.IsGoadedBy(game.Alice, foe));

        var result = await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: 20).WaitAsync(HangGuard.Bound);
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Equal(0, game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }
}
