using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

internal sealed class RepeatThisTurnSpellRow : SpellInstructionRow
{
    internal override string Id => "repeat-this-turn";

    internal override bool Candidate(string paragraph) => RepeatThisTurnFamily.Candidate(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        grammar.Read<EffectDef.RepeatThisTurn>(NodeKind.Effect, words);

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.RepeatThisTurn repeat }
        && RepeatThisTurnFamily.Proved(repeat.Trigger);
}
