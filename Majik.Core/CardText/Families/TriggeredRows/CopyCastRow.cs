using Majik.Core.Definitions;
using Majik.Core.Services;

namespace Majik.Core.CardText.Families;

/// <summary>Copy the exact spell that triggered this ability (CR 608.2h, 707.10, 707.10c).</summary>
internal sealed class CopyCastRow : TriggerInstructionRow
{
    internal const string Words = "copy that spell. You may choose new targets for the copy";
    internal const string OwnCast = "copy it";

    internal override string Id => "copy-cast";
    internal override bool Joins(EffectDef effect) => false;
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.ExactCast;
    internal override bool Records(EffectDef effect) => Matches(effect);
    internal override bool Matches(EffectDef effect) => effect is EffectDef.CopySpell
        { Subject: SpellCopySubject.TriggeringCast, Policy: SpellCopyTargetPolicy.Keep or SpellCopyTargetPolicy.MayChooseNew };

    internal override bool AcceptsEvent(TriggerDef trigger, EffectDef effect, ConditionDef? condition) =>
        effect is not EffectDef.CopySpell { Policy: SpellCopyTargetPolicy.Keep } || trigger.Referent == Referent.Source;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => phrase switch
    {
        { Text: Words, HasExactCast: true, AsStep: false } =>
            new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.MayChooseNew),
        { Text: OwnCast, HasExactCast: true, Referent: Referent.Source, AsStep: false } =>
            new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.Keep),
        _ => null,
    };

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        effect is EffectDef.CopySpell { Subject: SpellCopySubject.TriggeringCast } copy
            ? copy.Policy switch
            {
                SpellCopyTargetPolicy.MayChooseNew => Words,
                SpellCopyTargetPolicy.Keep => OwnCast,
                _ => null,
            }
            : null;
}
