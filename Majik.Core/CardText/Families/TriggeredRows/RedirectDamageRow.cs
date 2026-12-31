using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>CR 614.9, 616.1. A resolving spell or activation can redirect later damage.</summary>
internal sealed class RedirectDamageRow : TriggerInstructionRow
{
    internal override string Id => "redirect-damage";
    internal override bool HasTriggerRoute => false;
    internal override bool ReservesLegacyRecords => false;
    internal override InstructionExposure Exposure { get; } =
        new(typeof(EffectDef.RedirectDamage), InstructionHost.Spell | InstructionHost.Activation,
            [DamageRedirectWords.All, DamageRedirectWords.Next, DamageRedirectWords.Choose]) { RequiredText = " instead" };

    internal override bool Records(EffectDef effect) => effect is EffectDef.RedirectDamage;
    internal override bool Matches(EffectDef effect) => Records(effect);
    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        effect is EffectDef.RedirectDamage redirect && redirect.TargetCount == targets.Count;
    internal override TriggerOffer Needs(EffectDef effect) => effect.SelfWords is { } words
        ? Named(words, TriggerOffer.SourcePermanent) : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session)
    {
        if (DamageRedirectWords.Read(phrase, session) is not { } read) return null;
        string? printedSelf = null;
        if (phrase.Card is { } card)
            SelfReference.MarkNames(phrase.Text, card, (name, _) => printedSelf = name);
        return new EffectDef.RedirectDamage(read.Match, read.Destination, read.NextEvent, read.Wording, read.ActiveOutcome)
            { PrintedSelf = printedSelf };
    }

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.RedirectDamage redirect
            ? DamageRedirectWords.Print(redirect.Damage, redirect.Destination, redirect.NextEvent, redirect.Wording,
                renderer, activeOutcome: redirect.ActiveOutcome, self: redirect.PrintedSelf)
            : null;
}
