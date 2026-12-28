using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The spell draws and discards in printed order. The discard's reflexive clause supplies the only targets
/// (CR 608.2c, 603.12), so the spell can be cast without any creatures on the board.</summary>
internal sealed class DiscardReflexiveSpellRow : SpellInstructionRow
{
    internal const string Key = "discard-reflexive";

    internal override string Id => Key;

    internal override bool Candidate(string paragraph) =>
        paragraph.Contains(". " + DiscardReflexiveRow.Start, StringComparison.Ordinal)
        && (paragraph.StartsWith("Draw ", StringComparison.Ordinal) || paragraph.StartsWith("Discard ", StringComparison.Ordinal));

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        DiscardReflexiveRow.ReadInstructions(words.Text, words.Card);

    internal override bool Accepts(SpellDef spell) =>
        spell.Targets.Count == 0 && DiscardReflexiveRow.PrintInstructions(spell.Effect) is not null;

    internal override string? Render(SpellDef spell) => DiscardReflexiveRow.PrintInstructions(spell.Effect);
}
