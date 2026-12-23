using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Prevent all combat damage that would be dealt this turn." (CR 510.2, 514.2, 615.1, 615.5).</summary>
internal sealed class PreventCombatDamageSpellRow : ListedSpellRow
{
    private const string Words = "prevent all combat damage that would be dealt this turn";

    private static readonly IReadOnlyList<Instruction> List =
        [new(Words, null, static _ => new EffectDef.PreventCombatDamageThisTurn(null))];

    private protected override IReadOnlyList<Instruction> Instructions => List;

    internal override string Id => "prevent-combat-damage";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Prevent all combat damage ", StringComparison.Ordinal);
}
