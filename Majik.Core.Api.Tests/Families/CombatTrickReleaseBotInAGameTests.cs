using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed class CombatTrickReleaseBotInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATrickUntapsABlockerWhenItCanStopTheAttacker(bool client)
    {
        foreach (var tapped in new[] { false, true })
        {
            using var game = Table(client);
            var defender = (Permanent)game.Place(game.Alice, "Hill Giant");
            var attacker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
            if (tapped) defender.Tap();
            attacker.ClearSummoningSickness();
            game.SetAgent(game.Bob, game.Script(game.Bob));
            if (tapped) game.Script(game.Bob).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
            game.Place(game.Alice, "Forest");
            game.Place(game.Alice, "Forest");
            var trick = game.Place(game.Alice, "Savage Surge", ZoneType.Hand);
            var casts = game.Record<SpellCastEvent>();

            await game.RunTurnAsync(game.Bob, 2);

            if (tapped)
            {
                Assert.Same(defender, Assert.IsType<Spell>(Assert.Single(casts).Spell).ChosenTargets[0]);
                Assert.Equal(ZoneType.Graveyard, trick.Zone);
            }
            else
            {
                Assert.Empty(casts);
                Assert.Equal(ZoneType.Hand, trick.Zone);
            }
            Assert.Equal(tapped ? ZoneType.Graveyard : ZoneType.Battlefield, attacker.Zone);
            SeatBots(game, client);
            await Finish(game);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotHoldsTheShrinkUntilItHasAnOpposingVictim(bool client)
    {
        using var game = Table(client);
        var own = game.Place(game.Alice, "Elite Vanguard");
        var largerOpponent = game.Place(game.Players[^1], "Hill Giant");
        game.Place(game.Alice, "Swamp");
        var trick = game.Place(game.Alice, "Stabbing Pain", ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        await game.RunTurnAsync(game.Alice, 2);
        Assert.Empty(casts);
        Assert.Equal(ZoneType.Hand, trick.Zone);
        var opposing = game.Place(game.Players[^1], "Elite Vanguard");
        await game.RunTurnAsync(game.Alice, 3);
        Assert.Same(opposing, Assert.IsType<Spell>(Assert.Single(casts).Spell).ChosenTargets[0]);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
        Assert.Equal(ZoneType.Battlefield, largerOpponent.Zone);
        Assert.Equal(ZoneType.Graveyard, opposing.Zone);
        await Finish(game);
    }

    private static TestGame Table(bool client)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 9)]);
        var game = new TestGame(seat, seat, seat, seed: Seed, dave: seat);
        SeatBots(game, client);
        return game;
    }

    private const int Seed = 483;

    private static void SeatBots(TestGame game, bool client)
    {
        foreach (var (player, index) in game.Players.Select((player, index) => (player, index)))
            game.SetAgent(player, client == (index % 2 == 0)
                ? BotSeat.Create(player, "Default", Seed + index, "heuristic")
                : new HeuristicBotAgent());
    }

    private static async Task Finish(TestGame game)
    {
        var result = await game.PlayOnAsync(game.Carol, turn: 4, lastTurn: 20).WaitAsync(HangGuard.Bound);
        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.True(result.TurnsPlayed > 0);
    }
}
