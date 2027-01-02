using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>Everyone chooses from the permanents they control in APNAP order (CR 101.4, 608.2d).</summary>
internal sealed class EachPlayerReturnsSpellRow : SpellInstructionRow
{
    internal const string Partition = "each-player-returns";

    internal override string Id => Partition;

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Each player returns ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) => ReturnYouControlWords.Read(words, grammar);

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.ReturnChosenToOwnersHand { Who: Drawers.Each } chosen }
        && ReturnYouControlWords.Write(chosen) is not null;

    internal override string? Render(SpellDef spell) => ReturnYouControlWords.Write((EffectDef.ReturnChosenToOwnersHand)spell.Effect);
}
