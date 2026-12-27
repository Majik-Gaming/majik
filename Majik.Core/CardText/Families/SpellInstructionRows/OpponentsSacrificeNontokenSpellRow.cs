using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

internal sealed class OpponentsSacrificeNontokenSpellRow : SpellInstructionRow
{
    internal const string Partition = "opponents-sacrifice-nontoken";

    internal override string Id => Partition;
    internal override bool JoinsSteps => true;
    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith(OpponentsSacrificeNontokenEffectFamily.Prefix, StringComparison.OrdinalIgnoreCase);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        OpponentsSacrificeNontokenEffectFamily.ReadWords(words.Text);

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.OpponentsSacrifice sacrifice }
        && OpponentsSacrificeNontokenEffectFamily.Noun(sacrifice.What) is not null;
}
