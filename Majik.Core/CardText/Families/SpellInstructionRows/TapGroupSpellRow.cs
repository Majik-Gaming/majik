using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>A group tap as an instruction, including a spell mode (CR 700.2c, 701.26a).</summary>
internal sealed class TapGroupSpellRow : SpellInstructionRow
{
    internal override string Id => "tap-group";
    internal override bool JoinsSteps => true;

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Tap all ", StringComparison.Ordinal) || paragraph.StartsWith("Tap each ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => TapEffectFamily.ReadGroup(words, grammar);
    internal override bool Accepts(SpellDef spell) => Render(spell) is not null;
    internal override string? Render(SpellDef spell) => TapEffectFamily.StandaloneGroupWords(spell.Effect, spell.Targets);
}
