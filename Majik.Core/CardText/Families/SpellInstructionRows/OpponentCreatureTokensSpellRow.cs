using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>A single batch of creature tokens for the spell's controller, counted on resolution (CR 111.2, 608.2h).</summary>
internal sealed class OpponentCreatureTokensSpellRow : SpellInstructionRow
{
    internal const string Partition = "opponent-creature-tokens";

    internal override string Id => Partition;

    internal override bool Candidate(string paragraph) =>
        CreatureTokenEffectFamily.MayCountOpponents(paragraph.AsSpan().TrimEnd('.'));

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        Candidate(words.Text) && grammar.Read<EffectDef.CreateCreatureTokens>(NodeKind.Effect, words) is { } tokens
            && CreatureTokenEffectFamily.IsOpponentBatch(tokens) ? tokens : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.CreateCreatureTokens tokens }
        && CreatureTokenEffectFamily.IsOpponentBatch(tokens);
}
