using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>One spell goes to its owner's hand through the stack exit (CR 400.3, 608.2b).</summary>
internal sealed class ReturnTargetSpellRow : SpellInstructionRow
{
    internal override string Id => "return-target-spell";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Return target ", StringComparison.Ordinal)
        && paragraph.Contains(" spell", StringComparison.Ordinal)
        && paragraph.EndsWith(ReturnSpellToHandPhrase.Destination + ".", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        ReturnSpellToHandPhrase.Read(words.Text, grammar);

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target], Effect: EffectDef.ReturnSpellToOwnersHand { Slot: 0 } }
        && ReturnSpellToHandPhrase.Write(target) is not null;

    internal override string? Render(SpellDef spell) => ReturnSpellToHandPhrase.Write(spell.Targets[0]);
}
