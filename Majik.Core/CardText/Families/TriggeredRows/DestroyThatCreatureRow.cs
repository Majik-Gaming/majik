using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Destroy the exact creature named by an event (CR 400.7, 701.8).</summary>
internal sealed class DestroyThatCreatureRow : TriggerInstructionRow
{
    internal const string Words = "destroy that creature";

    internal override string Id => "destroy-that-creature";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Destroy { Who: Affected.TriggeringPermanent };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Destroy
    {
        Who: Affected.TriggeringPermanent { PrintedReference: "that creature" },
        CantBeRegenerated: false,
    };

    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.CombatDealer;

    internal override bool Joins(EffectDef effect) => true;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase is { Text: Words, Referent: Referent.TriggeringPermanent }
            ? new EffectDef.Destroy(new Affected.TriggeringPermanent("that creature")) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) => Words;
}
