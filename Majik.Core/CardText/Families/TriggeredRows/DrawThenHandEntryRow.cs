using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Draw, then put up to the printed number of cards from the updated hand onto the battlefield (CR 608.2c).
/// Like the other joined instructions, this row uses the standard draw and entry effects (CR 121.2, 603.6a).</summary>
internal sealed class DrawThenHandEntryRow : TriggerInstructionRow
{
    internal override string Id => "draw-then-hand-entry";

    internal override bool Records(EffectDef effect) => Matches(effect);

    internal override bool Matches(EffectDef effect) => HandEntryRows.IsDrawThenCountedEntry(effect);

    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        HandEntryRows.HasCountedEntryWords(phrase.Text)
            ? HandEntryRows.ReadDrawThenEntry(phrase, session) : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) =>
        HandEntryRows.RenderDrawThenEntry((EffectDef.Instructions)effect, renderer);
}
