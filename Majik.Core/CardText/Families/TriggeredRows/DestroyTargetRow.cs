using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "destroy target ..." and "destroy up to one target ..." (CR 701.8a): one permanent, chosen as the ability is put on the
/// stack (CR 603.3d) and asked again as it resolves (CR 608.2b). What may be chosen is the words' own: a phrase that names
/// the event ("that player controls") is not read, and "another" and "blocking this creature" are measured from the source.
/// </summary>
internal sealed class DestroyTargetRow : TriggerInstructionRow
{
    internal override string Id => "destroy-target";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Destroy;

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Destroy
        { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null }, CantBeRegenerated: false };

    internal override bool Takes(IReadOnlyList<TargetSpec> targets) => targets is
    [
        {
            Min: 0 or 1, Max: 1, Rules: { DistinctFromRequest: null, ControlledByRequest: null },
            Filter: ZoneSelector { Zone: ZoneType.Battlefield },
        },
    ];

    internal override TriggerOffer NeedsOf(IReadOnlyList<TargetSpec> targets) =>
        targets[0].Rules.NotItsSource ? TriggerOffer.Source : TriggerOffer.None;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
