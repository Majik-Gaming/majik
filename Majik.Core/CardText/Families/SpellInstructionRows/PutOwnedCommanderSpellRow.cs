using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Move an owned commander as a spell paragraph or mode (CR 608.2d, 700.2, 903.3).</summary>
internal sealed class PutOwnedCommanderSpellRow : SpellInstructionRow
{
    internal override string Id => "put-owned-commander";
    internal override bool JoinsSteps => true;
    internal override bool Candidate(string paragraph) =>
        paragraph.Contains(PutOwnedCommanderEffectFamily.CommandZone, StringComparison.Ordinal);
    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        Candidate(words.Text) && grammar.Read<EffectDef.PutOwnedCommander>(NodeKind.Effect, words)
            is { HasteAndReturn: false } move ? move : null;
    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.PutOwnedCommander { HasteAndReturn: false } };
}
