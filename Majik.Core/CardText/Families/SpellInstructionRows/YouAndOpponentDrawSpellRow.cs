using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>The spell and mode carrier of a paired draw (CR 121.2c, 608.2b, 700.2c).</summary>
internal sealed class YouAndOpponentDrawSpellRow : SpellInstructionRow
{
    internal override string Id => "you-and-opponent-draw";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith(PairedDrawPhrase.SentenceStart, StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => PairedDrawPhrase.Read(words, grammar);

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets: [var target] } && target == TargetSpec.Opponent()
        && PairedDrawPhrase.Render(spell.Effect, slot: 0) is not null;

    internal override string Render(SpellDef spell) => PairedDrawPhrase.Render(spell.Effect, slot: 0)!;
}
