using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>CR 701.10e, 700.2c. A counter-doubling spell instruction, including a chosen mode and an ordered step.</summary>
internal sealed class DoubleCountersSpellRow : SpellInstructionRow
{
    internal override string Id => "double-counters";
    internal override bool JoinsSteps => true;
    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith(DoubleCountersEffectFamily.Prefix, StringComparison.OrdinalIgnoreCase);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        grammar.Read<EffectDef.DoubleCounters>(NodeKind.Effect, words);

    internal override bool Accepts(SpellDef spell) => spell.Effect is EffectDef.DoubleCounters effect
        && DoubleCountersEffectFamily.Takes(effect, spell.Targets);
}
