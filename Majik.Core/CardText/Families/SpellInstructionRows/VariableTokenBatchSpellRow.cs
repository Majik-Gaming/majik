using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Create a single batch of X tokens (CR 107.3a, 107.3c, 111.2, 701.7a). A spell mode or an earlier
/// or later instruction uses the same typed token creation and the frame's announced value.</summary>
internal sealed class VariableTokenBatchSpellRow : SpellInstructionRow
{
    internal const string Partition = "variable-token-batch";
    internal override string Id => Partition;
    internal override bool JoinsSteps => true;
    internal override bool Candidate(string paragraph) => TokenBatchCount.Starts(paragraph);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        Candidate(words.Text)
            && grammar.Read<EffectDef>(NodeKind.Effect, words with
                {
                    ReadsTokenBatchAmount = true,
                    ReadsTokenSpellPayment = true,
                    ReadsPaidCreature = words.ReadsPaidCreature || ObjectAmountWords.NamesSacrificedCreature(words.Text)
                        && (words.Card?.OracleText is null || ObjectAmountCosts.SpellPaysOneCreature(words.Card)),
                }) is { } effect
            && TokenBatchCount.IsVariableCreation(effect) ? effect : null;

    internal override bool Accepts(SpellDef spell) =>
        spell.Targets.Count == 0 && TokenBatchCount.IsVariableCreation(spell.Effect);
}
