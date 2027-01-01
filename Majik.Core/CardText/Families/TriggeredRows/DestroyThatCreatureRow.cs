using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Destroy the exact permanent named by an event (CR 400.7, 701.8).</summary>
internal sealed class DestroyThatCreatureRow : TriggerInstructionRow
{
    internal const string Words = "destroy that creature";

    private const string It = "destroy it";
    private const string NoRegeneration = ". It can't be regenerated";

    private const string ItWithoutRegeneration = It + NoRegeneration;
    private const string WordsWithoutRegeneration = Words + NoRegeneration;

    internal override string Id => "destroy-that-creature";

    internal override bool Records(EffectDef effect) => effect is EffectDef.Destroy { Who: Affected.TriggeringPermanent };

    internal override bool Matches(EffectDef effect) => effect is EffectDef.Destroy
    { Who: Affected.TriggeringPermanent { PrintedReference: "that creature" or "it" }, OnlyWithManaValue: null };

    internal override TriggerOffer Needs(EffectDef effect) => effect is EffectDef.Destroy
        { Who: Affected.TriggeringPermanent { PrintedReference: "it" } }
        ? TriggerOffer.Object : TriggerOffer.CombatDealer;

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.Destroy { Who: Affected.TriggeringPermanent { PrintedReference: "it" } }
        || trigger is TriggerDef.WatchedDamage { NamedPermanent: not null } or TriggerDef.BecomesTapped { Attached: not null };

    internal override bool Joins(EffectDef effect) => true;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase is { Text: Words, Referent: Referent.TriggeringPermanent }
            ? new EffectDef.Destroy(new Affected.TriggeringPermanent("that creature"))
            : phrase is { Referent: Referent.TriggeringPermanent, Text: WordsWithoutRegeneration }
                ? new EffectDef.Destroy(new Affected.TriggeringPermanent("that creature")) { CantBeRegenerated = true }
            : phrase is { Referent: Referent.TriggeringPermanent, Text: It or ItWithoutRegeneration }
                ? new EffectDef.Destroy(new Affected.TriggeringPermanent("it")) { CantBeRegenerated = phrase.Text != It } : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) => effect is EffectDef.Destroy
        { Who: Affected.TriggeringPermanent { PrintedReference: "it" } } destroy
        ? It + (destroy.CantBeRegenerated ? NoRegeneration : "")
        : effect is EffectDef.Destroy { CantBeRegenerated: true } ? WordsWithoutRegeneration : Words;
}
