using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private sealed class AttacksAloneCase : ForkCase
    {
        internal override Shape Shape => new(
            new TriggerDef.AttacksAlone(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardType.Creature))),
            new EffectDef.LoseLife(LifeLosers.DefendingPlayer, QuantityDef.Of(1)),
            (game, _) =>
            {
                var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
                LiveAttack.Declare(game.Alice, game.Carol, attacker);
                return Evaluate(game, new CreatureAttacksEvent(attacker, game.Carol) { DeclaredCount = 1 });
            });
    }

    private sealed class DeclaredGroupCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.DeclaredGroup(TriggerDef.DeclaredGroupForm.YouAttackPlayer),
            new EffectDef.ModifyPt(new Affected.DeclaredAttackers(), QuantityDef.Of(2), QuantityDef.Of(0), DurationDef.UntilEndOfTurn),
            (game, _) =>
            {
                var attacker = (Permanent)game.Place(game.Alice, "Grizzly Bears");
                var combat = LiveAttack.Declare(game.Alice, game.Carol, attacker);
                var group = ImmutableArray.Create(new TriggeringObject(attacker, attacker.Ref));
                return Evaluate(game, new AttackedTargetEvent(new AttackersDeclaredEvent(combat), game.Carol, group));
            });
    }
}
