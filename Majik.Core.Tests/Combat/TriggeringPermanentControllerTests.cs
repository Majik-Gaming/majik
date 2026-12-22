using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Combat;

public sealed class TriggeringPermanentControllerTests
{
    // CR 102.2, 109.5, 508.3a: whose declared attacker the ability watches, for its controller's and another player's creature.
    [Theory]
    [InlineData(TriggerPlayer.You, true, true, "a creature you control attacks")]
    [InlineData(TriggerPlayer.You, false, false, "a creature you control attacks")]
    [InlineData(TriggerPlayer.AnOpponent, true, false, "a creature an opponent controls attacks")]
    [InlineData(TriggerPlayer.AnOpponent, false, true, "a creature an opponent controls attacks")]
    [InlineData(TriggerPlayer.APlayer, true, true, "a creature attacks")]
    [InlineData(TriggerPlayer.APlayer, false, true, "a creature attacks")]
    public async Task TheScopeSelectsWhoseAttackersTrigger(TriggerPlayer whose, bool own, bool fires, string words)
    {
        using var game = new TestGame(new(Deck: ["Mountain", "Mountain"]), new(Deck: ["Mountain", "Mountain"]), new());
        var frame = new TriggeredAbilityDef(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardType.Creature), whose),
            new EffectDef.DealDamage(new Affected.TriggeringPermanentController(), QuantityDef.Of(1), new Affected.TriggeringPermanent()));
        var observer = (Permanent)DefinitionBuild.Build(
            CardDefinition.Enchantment("Attack observer", "").WithAbility(frame).Build(), game.Alice);
        game.Place(game.Alice, observer);
        Assert.Equal("Attack observer: " + words, Assert.Single(Assert.Single(observer.Abilities.OfType<TriggeredAbility>()).Effects).Description);
        var active = own ? game.Alice : game.Bob;
        var attacker = game.Place(active, new Creature("Test attacker", "1", 3, 3));
        attacker.ClearSummoningSickness();
        var hits = game.Record<DamageDealtEvent>();
        var attacks = game.Record<CreatureAttacksEvent>();
        game.Script(active).QueueAttackers(new CombatPlan([new(attacker, game.Carol)]));

        await game.RunTurnAsync(active);

        Assert.Equal(fires ? 1 : 0, hits.Count(hit => hit.DamageType == DamageType.Ability && hit.TargetPlayer == active));
        Assert.Same(attacker, Assert.Single(attacks).Attacker);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task DamageReadsTheRecordedAttackersCurrentOrLastController(bool steal, bool returnCreature)
    {
        using var game = new TestGame(alice: new(Deck: ["Mountain", "Mountain"]), bob: new(), carol: new());
        var effect = new EffectDef.DealDamage(new Affected.TriggeringPermanentController(), QuantityDef.Of(2),
            new Affected.TriggeringPermanent());
        var frame = new TriggeredAbilityDef(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardType.Creature)), effect);
        var observer = (Permanent)DefinitionBuild.Build(
            CardDefinition.Enchantment("Attack observer", "").WithAbility(frame).Build(), game.Alice);
        game.Place(game.Alice, observer);
        var attacker = game.Place(game.Alice, new Creature("Test attacker", "1", 3, 3));
        attacker.ClearSummoningSickness();
        var original = attacker.Ref;
        var hits = game.Record<DamageDealtEvent>();
        var recipient = steal ? game.Carol : game.Alice;

        var agent = game.Script(game.Alice);
        agent.QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));
        agent.QueuePriorityAt(StepStateType.DeclareAttackers, ctx =>
        {
            var waiting = Assert.IsType<TriggeredAbility>(Assert.Single(ctx.Stack.GetAll()));
            Assert.Equal(original, waiting.TriggeringObject?.Object);
            if (steal) game.Services.Effects.Register(ControlEffects.Gain(attacker, game.Carol));
            if (returnCreature)
            {
                game.PushSpell(game.Alice, new Instant("Return response", "0"),
                    new Effect("Move and return", async resolution =>
                    {
                        await Fx.MoveToGraveyardAsync([attacker], resolution);
                        await Fx.ReturnFromGraveyardToBattlefieldAsync(attacker, game.Alice, resolution, game.Services.Zones);
                        Assert.Same(game.Alice, attacker.Controller);
                        Assert.NotEqual(original, attacker.Ref);
                    }));
            }
            return PriorityAction.Pass;
        });

        var life = recipient.LifeTotal;
        await game.RunTurnAsync(game.Alice);

        var hit = Assert.Single(hits, damage => damage.DamageType == DamageType.Ability);
        Assert.Equal(original, hit.ExplicitSource?.Object);
        Assert.Same(recipient, hit.TargetPlayer);
        Assert.Same(recipient, hit.DealingController);
        Assert.Same(attacker, hit.SourceCard);
        Assert.Equal(2, hit.Amount);
        Assert.Equal(life - 2, recipient.LifeTotal);
    }
}
