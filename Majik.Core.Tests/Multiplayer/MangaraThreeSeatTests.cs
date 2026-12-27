using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class MangaraThreeSeatTests
{
    private const string Name = "Mangara, the Diplomat";

    [Fact]
    [ThreeSeatProof(Name, 2, OpponentWordings.AnOpponent)]
    public async Task EachOpponentCanTriggerTheDefenderWithOneDeclaration()
    {
        using var game = Table();
        var walker = (Permanent)game.Place(game.Alice, "Karn, the Great Creator");
        var draws = 0;
        foreach (var opponent in new[] { game.Bob, game.Carol })
        {
            var other = opponent == game.Bob ? game.Carol : game.Bob;
            var one = ReadyBear(game, opponent);
            var two = ReadyBear(game, opponent);
            var elsewhere = ReadyBear(game, opponent);
            game.Script(opponent).QueueAttackers(new CombatPlan(
                [new(one, game.Alice), new(two, walker), new(elsewhere, other)]));
            await game.RunTurnAsync(opponent, turn: draws + 2);
            Assert.Equal(++draws, game.Alice.Zones.Hand.Count);
        }
    }

    [Fact]
    [ThreeSeatProof(Name, 3, OpponentWordings.AnOpponent)]
    public async Task EachOpponentCanCastTheirOwnSecondSpellOnTheSameTurn()
    {
        using var game = Table();
        game.SetTurn(game.Alice);
        await CastFog(game, game.Alice);
        await CastFog(game, game.Alice);
        await CastFog(game, game.Bob);
        await CastFog(game, game.Carol);
        Assert.Equal(0, game.Alice.Zones.Hand.Count);
        await CastFog(game, game.Carol);
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
        await CastFog(game, game.Bob);
        Assert.Equal(2, game.Alice.Zones.Hand.Count);
    }

    private static TestGame Table()
    {
        var seat = new TestSeat(Deck: ["Forest", "Forest", "Forest"]);
        var game = new TestGame(seat, seat, seat);
        game.Place(game.Alice, Name);
        return game;
    }

    private static Permanent ReadyBear(TestGame game, Player player)
    {
        var creature = (Permanent)game.Place(player, "Grizzly Bears");
        creature.ClearSummoningSickness();
        return creature;
    }

    private static async Task CastFog(TestGame game, Player player)
    {
        var spell = game.Place(player, "Fog", ZoneType.Hand);
        game.AddMana(player, "G");
        Assert.True(await game.CastAsync(player, spell));
        await game.ResolveAsync();
    }
}
