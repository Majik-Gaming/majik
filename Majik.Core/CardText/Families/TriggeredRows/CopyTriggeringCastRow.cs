using Majik.Core.Definitions;
using Majik.Core.Services;

namespace Majik.Core.CardText.Families;

/// <summary>A conditional copy with a fallback for either a failed condition or a prohibited copy (CR 101.2, 707.10).</summary>
internal sealed class CopyTriggeringCastRow : TriggerInstructionRow
{
    internal const string Words = "copy that spell if it targets a permanent or player, and you may choose new targets for the copy. If you don't copy a spell this way, draw a card";

    internal override string Id => "copy-triggering-cast-or-draw";
    internal override TriggerOffer Needs(EffectDef effect) => TriggerOffer.ExactCast;
    internal override bool Records(EffectDef effect) => effect is EffectDef.CopyTriggeringCastOrDraw;
    internal override bool Matches(EffectDef effect) => effect is EffectDef.CopyTriggeringCastOrDraw
    {
        Copy.Policy: SpellCopyTargetPolicy.MayChooseNew,
        Fallback.Count: QuantityDef.Fixed { Value: 1 },
    };

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase is { Text: Words, HasExactCast: true, AsStep: false }
            ? new EffectDef.CopyTriggeringCastOrDraw(
                new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.MayChooseNew),
                new EffectDef.Draw(QuantityDef.Of(1))) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) => Matches(effect) ? Words : null;
}
