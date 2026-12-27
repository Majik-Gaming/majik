using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>One batch grant, with its price in the second sentence (CR 611.2c, 702.34a).</summary>
internal sealed class GroupFlashbackSpellRow : ListedSpellRow
{
    private static readonly IReadOnlyList<Instruction> List =
    [
        new("each instant and sorcery card in your graveyard gains flashback until end of turn. The flashback cost is equal to its mana cost",
            null, static _ => new EffectDef.GrantGraveyardFlashback()),
    ];

    private protected override IReadOnlyList<Instruction> Instructions => List;
    internal override string Id => "group-flashback";
    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Each instant and sorcery card in your graveyard gains flashback ", StringComparison.Ordinal);
}
