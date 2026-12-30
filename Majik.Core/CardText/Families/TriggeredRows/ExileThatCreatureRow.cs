using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Exile the creature named by the event if it is still the same permanent (CR 400.7, 701.13a).</summary>
internal sealed class ExileThatCreatureRow : TriggerInstructionRow
{
    internal override string Id => "exile-that-creature";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Exile { Who: Affected.TriggeringPermanent };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Exile
    {
        Who: Affected.TriggeringPermanent { PrintedReference: "that creature" },
        ForLinked: false,
        UntilSourceLeaves: null,
    };

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.BattlefieldCreature;

    internal override bool Joins(EffectDef effect) => false;
}
