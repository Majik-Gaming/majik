using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>CR 701.22, 701.20, 121.2. Scry, then optionally reveal to draw on a matching kind.</summary>
internal sealed class ScryThenOptionalRevealSpellRow : SpellInstructionRow
{
    internal override string Id => "scry-then-optional-reveal";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Scry ", StringComparison.Ordinal)
        && paragraph.Contains(OptionalTopRevealWords.Reveal, StringComparison.Ordinal);

    internal override bool ReadsLeaning(string paragraph) => Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        OptionalTopRevealWords.Read(words, grammar, LibraryOperation.Scry, requiresFallback: false);

    internal override bool Accepts(SpellDef spell) => spell.Targets.Count == 0
        && OptionalTopRevealWords.Shape(spell.Effect, LibraryOperation.Scry, requiresFallback: false) is not null;

    internal override string? Render(SpellDef spell) =>
        OptionalTopRevealWords.Write(spell.Effect, LibraryOperation.Scry, requiresFallback: false);
}
