using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatReleaseRulesTests
{
    [Fact]
    [ThreeSeatProof("Curious Colossus", 1, OpponentWordings.TargetOpponent)]
    public async Task TheColossusChangesOnlyCreaturesControlledByTheChosenOpponent()
    {
        using var game = new TestGame(carol: new());
        var bobs = (Permanent)game.Place(game.Bob, "Air Elemental");
        var carols = (Permanent)game.Place(game.Carol, "Air Elemental");
        var carolsOther = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([game.Carol]);
        await game.EnterAsync(game.Alice, "Curious Colossus");
        await game.ResolveAsync();

        // CR 608.2h and 611.2c: determine the affected group at resolution.
        foreach (var changed in new[] { carols, carolsOther })
        {
            Assert.Equal((1, 1), (changed.GetEffectivePower(), changed.GetEffectiveToughness()));
            Assert.True(CurrentCharacteristics.HasSubtype(changed, CardSubtype.Coward));
        }
        Assert.True(CurrentCharacteristics.HasSubtype(carols, CardSubtype.Elemental));
        Assert.False(carols.HasEffectiveKeyword("Flying"));
        Assert.Equal((4, 4), (bobs.GetEffectivePower(), bobs.GetEffectiveToughness()));
        Assert.True(bobs.HasEffectiveKeyword("Flying"));
    }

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
