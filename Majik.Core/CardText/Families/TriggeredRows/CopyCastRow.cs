using Majik.Core.Definitions;
using Majik.Core.Services;

namespace Majik.Core.CardText.Families;

/// <summary>Copy the exact spell that triggered this ability (CR 608.2h, 707.10c).</summary>
internal sealed class CopyCastRow : TriggerInstructionRow
{
    internal const string Words = "copy that spell. You may choose new targets for the copy";

    internal override string Id => "copy-cast";
    internal override bool Joins(EffectDef effect) => false;
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.ExactCast;
    internal override bool Records(EffectDef effect) => Matches(effect);
    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.CopySpell { Subject: SpellCopySubject.TriggeringCast, Policy: SpellCopyTargetPolicy.MayChooseNew };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase is { Text: Words, HasExactCast: true, AsStep: false }
            ? new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.MayChooseNew)
            : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) => Matches(effect) ? Words : null;
}
