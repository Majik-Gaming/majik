using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"You may put a green creature card from your hand onto the battlefield.": the spell's controller chooses as
/// it resolves (CR 608.2d). The words are <see cref="HandEntryEffectFamily"/>'s.</summary>
internal sealed class HandEntrySpellRow : SpellInstructionRow
{
    internal override string Id => "hand-entry";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("You may put ", StringComparison.Ordinal)
        && paragraph.Contains(" from your hand onto the battlefield", StringComparison.Ordinal);

    internal override bool ReadsLeaning(string paragraph) =>
        Candidate(paragraph) && paragraph.EndsWith('.') && HandEntryEndStepWords.MayHaveRider(paragraph.AsSpan(0, paragraph.Length - 1));

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.StartsWith("you may put ", StringComparison.Ordinal)
            ? (EffectDef?)HandEntryEndStepWords.Read(words.Text)
                ?? grammar.Read<EffectDef.MayPutFromHand>(NodeKind.Effect, words)
            : null;

    internal override bool Accepts(SpellDef spell) => spell.Targets.Count == 0 && HandEntryEndStepWords.Accepts(spell.Effect);

    internal override string? Render(SpellDef spell) =>
        spell.Effect is EffectDef.HandEntryWithEndStep delayed ? HandEntryEndStepWords.Words(delayed) : null;
}
