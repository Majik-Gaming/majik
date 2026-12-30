using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Layers;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    private static EffectDef PumpNamedCreature() => new EffectDef.ModifyPt(new Affected.TriggeringPermanent("that creature"),
        QuantityDef.Of(1), QuantityDef.Of(1), DurationDef.UntilEndOfTurn);

    private sealed class BlocksCreatureSelfCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.BlocksCreatureSelf(), PumpNamedCreature(),
            (game, bearer) => Evaluate(game, new AttackerBlockedByCreature(
                (Permanent)game.Place(game.Bob, "Grizzly Bears"), bearer, putBlocking: false)));
    }

    private sealed class HitsCreatureSelfCase : ForkCase
    {
        internal override Shape Shape => new(new TriggerDef.HitsCreatureSelf(), PumpNamedCreature(),
            (game, bearer) => Evaluate(game, new CombatDamageDealtEvent(
                bearer, (Permanent)game.Place(game.Bob, "Grizzly Bears"), 1)));
    }
}
