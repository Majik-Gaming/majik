using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class AttackingTokenBatchThreeSeatTests
{
    private const string Rite = "Rite of Ascension";

    [Fact]
    [ThreeSeatProof(Rite, 1, OpponentWordings.EachOpponent)]
    public async Task BothDeclaredOpponentsCountAndTheDefendersAreChosenSeparately()
    {
        var seat = new TestSeat(Deck: ["Mountain", "Mountain", "Mountain", "Mountain"]);
        using var game = new TestGame(seat, seat, seat);
        game.SetTurn(game.Alice);
        var rite = game.Place(game.Alice, Rite, ZoneType.Hand);
        game.AddMana(game.Alice, "2RW");
        Assert.True(await game.CastAsync(game.Alice, rite));
        await game.ResolveAsync();
        var first = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var second = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        first.ClearSummoningSickness();
        second.ClearSummoningSickness();
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(first, game.Bob), new(second, game.Carol)]));
        script.QueueChoice(_ => [game.Carol]);
        script.QueueChoice(_ => [game.Bob]);
        var destinations = new List<AttackTarget>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is not { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } token }) return;
            Assert.True(token.IsTapped);
            var attack = Assert.IsType<Attack>(game.Game.Combat!.AttackOf(token));
            Assert.False(attack.Declared);
            destinations.Add(attack.Target);
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal([AttackTarget.Player(game.Carol), AttackTarget.Player(game.Bob)], destinations);
        Assert.Equal(16, game.Bob.LifeTotal);
        Assert.Equal(16, game.Carol.LifeTotal);
    }
}
