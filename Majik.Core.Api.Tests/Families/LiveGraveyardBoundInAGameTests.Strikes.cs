using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LiveGraveyardBoundInAGameTests
{
    // CR 510.4, 615.7, 702.4b. The first hit spends the shield. Only the second can return the three-drop.
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    public void BothForecastsUseEachStrikesOwnDamage(int prevented)
    {
        using var game = NewGame(false);
        var attacker = (Permanent)game.Place(game.Alice, Warsinger);
        game.Place(game.Alice, Three, ZoneType.Graveyard);
        using var scope = game.Game.EnterScope();
        var oneHit = AttackRewardPolicy.OnOpenHit(attacker, game.Bob);
        var oneCost = CombatHitBlockValue.Unblocked(game.Bob, attacker).Points;
        Assert.True(oneHit > 0 && oneCost > 0);

        ((Permanent)game.Place(game.Alice, "Fireshrieker")).AttachTo(attacker);
        var shield = new FiniteDamageShield(game.Bob, prevented);
        game.Services.Replacements.Register(shield);

        var reward = AttackRewardPolicy.OnOpenHit(attacker, game.Bob);
        var cost = CombatHitBlockValue.Unblocked(game.Bob, attacker).Points;
        Assert.Equal(prevented <= 3 ? (oneHit, oneCost) : (0d, 0), (reward, cost));
        Assert.Equal(prevented, shield.RemainingPool);
    }

    // CR 734.1, 608.2b. Cancelling a response leaves the waiting firing and its chosen target intact.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReversingAResponsePreservesTheHitsAmount(bool fourSeats)
    {
        using var game = NewGame(fourSeats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Warsinger);
        var target = game.Place(you, Three, ZoneType.Graveyard);
        var response = game.Place(you, "Giant Growth", ZoneType.Hand);
        game.Place(you, "Forest");
        var script = game.Script(you);
        script.QueueTargets([target]);
        script.QueueYesNo(true);
        var cancelled = false;
        script.QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.Single(game.Services.Stack.OnStack());
            script.QueueTargets([source]);
            script.QueueMana(_ =>
            {
                cancelled = true;
                return Majik.Core.Payments.PaymentAnswer.Cancelled;
            });
            return new PriorityAction.CastSpell(response, [source]);
        });
        Attack(game, source);

        await game.RunTurnAsync(you);

        Assert.True(cancelled);
        Assert.Equal(ZoneType.Hand, response.Zone);
        Assert.Equal(ZoneType.Battlefield, target.Zone);
    }

    // CR 400.7, 603.3d, 608.2b. The controller chooses from their own graveyard and decides only on resolution.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AStolenWarsingerOffersTheReturnOnlyIfTheCardIsStillThere(bool fourSeats, bool moved)
    {
        using var game = NewGame(fourSeats);
        var source = ScenarioKit.Steal(game, game.Bob, game.Alice, Warsinger);
        var target = game.Place(game.Alice, Three, ZoneType.Graveyard);
        game.Place(game.Bob, One, ZoneType.Graveyard);
        var script = game.Script(game.Alice);
        script.QueueTargets([target]);
        script.QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.Single(game.Services.Stack.OnStack());
            Assert.Empty(script.YesNoAsked);
            if (moved)
            {
                using var scope = game.Game.EnterScope();
                game.Services.Zones.MoveCard(target, ZoneType.Graveyard, ZoneType.Exile);
                game.Services.Zones.MoveCard(target, ZoneType.Exile, ZoneType.Graveyard);
            }
            else script.QueueYesNo(false);
            return PriorityAction.Pass;
        });
        Attack(game, source);

        await game.RunTurnAsync(game.Alice);

        Assert.Same(target, Assert.Single(Assert.Single(script.TargetRequestsSeen).LegalCandidates));
        Assert.Equal(moved ? 0 : 1, script.YesNoAsked.Count);
        Assert.Equal(ZoneType.Graveyard, target.Zone);
    }
}
