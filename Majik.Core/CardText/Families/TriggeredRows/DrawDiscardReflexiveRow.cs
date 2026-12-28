using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.12, 608.2c. The watched event starts a loot. Only the discard the loot made
/// can produce the separately targeted counter ability.</summary>
internal sealed class DrawDiscardReflexiveRow : TriggerInstructionRow
{
    internal const string Key = "draw-discard-reflexive";

    internal override string Id => Key;

    internal override bool Records(EffectDef effect) => Matches(effect);

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.Sequence
        {
            Steps: [EffectDef.Draw, EffectDef.WhenYouDo { Then.Effect: EffectDef.PutCounters, Continuation: null }],
        } && DiscardReflexiveRow.PrintInstructions(effect) is not null;

    internal override bool Joins(EffectDef effect) => false;

    internal override EffectDef? Read(Phrase phrase, Grammar.Session session) =>
        phrase.Text.StartsWith("draw ", StringComparison.Ordinal)
        && phrase.Text.Contains(". " + DiscardReflexiveRow.Start, StringComparison.Ordinal)
        && DiscardReflexiveRow.ReadInstructions(phrase.Text, phrase.Card) is { } effect && Matches(effect) ? effect : null;

    internal override string? Render(EffectDef effect, IRenderer renderer) => DiscardReflexiveRow.PrintInstructions(effect);
}
