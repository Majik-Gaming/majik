using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The triggered carrier for discarding and redrawing a whole hand (CR 603.3a, 608.2c).</summary>
internal sealed class WholeHandRedrawRow : TriggerInstructionRow
{
    internal override string Id => "whole-hand-redraw";

    internal override bool SaysItsOwnMay => true;

    internal override bool MayBeOptional(EffectDef effect) => false;

    internal override bool Records(EffectDef effect) => WholeHandRedrawPhrase.Matches(effect);

    internal override bool Matches(EffectDef effect) => Records(effect);

    internal override bool Joins(EffectDef effect) => true;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        WholeHandRedrawPhrase.Takes(effect, targets);

    internal override TriggerOffer Needs(EffectDef effect) =>
        effect is EffectDef.DiscardThenDrawThatMany redraw
            ? NamedPlayerWords.Needs(redraw.Who)
                | (redraw.DrawCount is { } amount && CountedAmountRow.ReadsTheSource(amount) ? TriggerOffer.Source : TriggerOffer.None)
            : TriggerOffer.None;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) => WholeHandRedrawPhrase.Read(phrase, session);
}
