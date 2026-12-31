using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Destroy the exact permanent named by an event (CR 400.7, 701.8).</summary>
internal sealed class DestroyThatCreatureRow : TriggerInstructionRow
{
    internal const string Words = "destroy that creature";
    private const string DestroyIt = "destroy it";

    internal override string Id => "destroy-that-creature";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Destroy { Who: Affected.TriggeringPermanent };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Destroy
    {
        Who: Affected.TriggeringPermanent { PrintedReference: "that creature" or "it" },
        CantBeRegenerated: false,
        OnlyWithManaValue: null,
    };

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.Destroy { Who: Affected.TriggeringPermanent { PrintedReference: "it" } }
            ? TriggerOffer.Object : TriggerOffer.CombatDealer;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.Destroy { Who: Affected.TriggeringPermanent { PrintedReference: "it" } }
        || trigger is TriggerDef.BecomesTapped { Attached: not null };

    internal override bool Joins(EffectDef effect) => true;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Referent == Referent.TriggeringPermanent ? phrase.Text switch
        {
            Words => new EffectDef.Destroy(new Affected.TriggeringPermanent("that creature")),
            DestroyIt => new EffectDef.Destroy(new Affected.TriggeringPermanent("it")),
            _ => null,
        } : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.Destroy { Who: Affected.TriggeringPermanent { PrintedReference: "it" } } ? DestroyIt : Words;
}
