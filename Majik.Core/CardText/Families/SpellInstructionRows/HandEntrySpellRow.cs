using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"You may put a green creature card from your hand onto the battlefield.": the spell's controller chooses as
/// it resolves (CR 608.2d). The words are <see cref="HandEntryEffectFamily"/>'s.</summary>
internal sealed class HandEntrySpellRow : SpellInstructionRow
{
    internal override string Id => "hand-entry";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("You may put ", StringComparison.Ordinal)
        && paragraph.Contains(" from your hand onto the battlefield", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        words.Text.EndsWith("onto the battlefield", StringComparison.Ordinal)
            || words.Text.EndsWith("onto the battlefield tapped", StringComparison.Ordinal)
                ? grammar.Read<EffectDef.MayPutFromHand>(NodeKind.Effect, words) : null;

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.MayPutFromHand put } && HandEntryRows.Plain(put);
}
