using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 701.10e. A counter-doubling instruction can follow any event that supplies its recipient.</summary>
internal sealed class DoubleCountersRow : TriggerInstructionRow
{
    internal override string Id => "double-counters";

    internal override bool Records(EffectDef effect) => effect is EffectDef.DoubleCounters;
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override bool Joins(EffectDef effect) => Matches(effect);
    internal override bool MayBeOptional(EffectDef effect) => Matches(effect);
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        DoubleCountersEffectFamily.Takes((EffectDef.DoubleCounters)effect, targets);

    internal override TriggerOffer Needs(EffectDef effect)
    {
        var who = ((EffectDef.DoubleCounters)effect).Who;
        return who.AsAntecedent switch
        {
            Referent.Source => Changes(who),
            Referent.TriggeringPermanent => TriggerOffer.Object,
            _ => TriggerOffer.None,
        };
    }
}
