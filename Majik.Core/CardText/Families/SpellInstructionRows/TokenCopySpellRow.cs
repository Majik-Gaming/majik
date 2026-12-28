using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Create a token that's a copy of target creature you control, except it isn't legendary.": the words
/// <see cref="TokenCopyPhrase"/> reads, as a spell.</summary>
internal sealed class TokenCopySpellRow : SpellInstructionRow
{
    internal override string Id => "token-copy";

    internal override bool Candidate(string paragraph) =>
        !paragraph.StartsWith("Exile ", StringComparison.Ordinal) && TokenCopyPhrase.Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => TokenCopyPhrase.Read(words.Text, grammar);

    internal override bool Accepts(SpellDef spell) => TokenCopyPhrase.Accepts(spell);

    internal override string? Render(SpellDef spell) => TokenCopyPhrase.Write(spell);

    internal override string Canonical(string words) => CopyExceptionPhrase.Canonical(words);
}
