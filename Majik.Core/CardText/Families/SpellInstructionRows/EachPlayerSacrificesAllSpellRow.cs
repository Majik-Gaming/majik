using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

internal sealed class EachPlayerSacrificesAllSpellRow : SpellInstructionRow
{
    internal const string Partition = "each-player-sacrifices-all";

    internal override string Id => Partition;
    internal override bool JoinsSteps => true;
    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith(EachPlayerSacrificesAllEffectFamily.Prefix, StringComparison.OrdinalIgnoreCase);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        EachPlayerSacrificesAllEffectFamily.ReadWords(words.Text);

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.EachPlayerSacrificesAll sacrifice }
        && EachPlayerSacrificesAllEffectFamily.Words(sacrifice.What) is not null;
}
