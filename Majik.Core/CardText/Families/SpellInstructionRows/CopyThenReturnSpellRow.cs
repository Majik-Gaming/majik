using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The return names the copy instruction's target; the last sentence is the copy's target policy (CR 608.2c, 707.10c).</summary>
internal sealed class CopyThenReturnSpellRow : SpellInstructionRow
{
    private const string Continuation = ", then return it to its owner's hand";

    internal override string Id => "copy-then-return-spell";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Copy target instant or sorcery spell, then return it ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        CopyTargetSpellRow.Read(words.Text, Continuation, grammar) is
            { Subject: SpellCopySubject.Target { Slot: var slot } } copy
            ? new EffectDef.Sequence(Seq.Of<EffectDef>(copy, new EffectDef.ReturnSpellToOwnersHand(slot))) : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.Sequence
        {
            Steps: [EffectDef.CopySpell { Subject: SpellCopySubject.Target { Slot: 0 } }, EffectDef.ReturnSpellToOwnersHand { Slot: 0 }],
        } sequence }
        && sequence.GetType() == typeof(EffectDef.Sequence)
        && CopyTargetSpellRow.TakesUnbounded(target);

    internal override string? Render(SpellDef spell) =>
        CopyTargetSpellRow.Print(spell.Targets[0], (EffectDef.CopySpell)((EffectDef.Sequence)spell.Effect).Steps[0], Continuation);
}
