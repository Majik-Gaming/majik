using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatReleaseRulesTests
{
    [Fact]
    [ThreeSeatProof("Farsight Adept", 1, OpponentWordings.TargetOpponent)]
    public async Task TheAdeptAndItsThirdSeatTargetDrawInTurnOrder()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Carol, "Forest", ZoneType.Library);
        var draws = game.Record<CardDrawnEvent>();
        game.SetTurn(game.Carol);
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.EnterAsync(game.Alice, "Farsight Adept");
        await game.ResolveAsync();

        // CR 121.2c: the active player draws first.
        Assert.Equal(new[] { game.Carol, game.Alice }, draws.Select(draw => draw.Player));
    }

    [Fact]
    [ThreeSeatProof("Black Widow, Daring Operative", 3, OpponentWordings.EachOpponent)]
    public async Task BlackWidowsAttackDrainsTheDefenderAndTheOtherOpponent()
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 5).ToArray());
        using var game = new TestGame(deck, deck, deck);
        var you = game.Alice;
        var widow = (Permanent)await game.EnterAsync(you, "Black Widow, Daring Operative");
        await game.ResolveAsync();
        game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        game.Place(you, "Hill Giant", ZoneType.Graveyard);
        widow.ClearSummoningSickness();
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(widow, game.Bob)]));
        await game.RunTurnAsync(you);

        // CR 102.2 and 608.2h: count the caster's two creature cards and apply the loss to both opponents.
        Assert.Equal(20, you.LifeTotal);
        Assert.Equal(15, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
    }
}
