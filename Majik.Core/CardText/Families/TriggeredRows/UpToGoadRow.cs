using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>One optional slot of creatures. Its printed cap is bound when the trigger is announced (CR 508.6, 603.3d).</summary>
internal sealed class UpToGoadRow : TriggerInstructionRow
{
    internal override string Id => "up-to-goad";

    internal override bool Records(EffectDef effect) =>
        effect is EffectDef.Goad { Who: Affected.Target { JoinedSource: null } or Affected.ControlledByTarget, Duration: var duration }
        && duration == DurationDef.UntilYourNextTurn;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Goad
        { Who: Affected.ControlledByTarget { Slot: 0 }, Duration: var groupDuration }
        && groupDuration == DurationDef.UntilYourNextTurn || effect is EffectDef.Goad
    {
        Who: Affected.Target { Slot: 0, JoinedSource: null, Distributive: var several, NoEach: var plain },
        Duration: var duration,
    } && several == plain && duration == DurationDef.UntilYourNextTurn;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [var target] && (effect is EffectDef.Goad { Who: Affected.ControlledByTarget }
            ? target == TargetSpec.Player()
            : TargetedGoadEffectFamily.IsOptionalCreatureSlot(target)
        && effect is EffectDef.Goad { Who: Affected.Target { Distributive: var several } }
        && several == (target.Max > 1));

    // CR 608.2c: it reads nothing an earlier step did.
    internal override bool Joins(EffectDef effect) => Matches(effect);
}
