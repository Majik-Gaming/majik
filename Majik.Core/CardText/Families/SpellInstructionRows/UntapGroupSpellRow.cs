using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Untap all creatures you control.": the group is picked as the spell resolves and untapped at once
/// (CR 608.2c, 701.26b). The groups are a closed list of the ones spells print alone.</summary>
internal sealed class UntapGroupSpellRow : ListedSpellRow
{
    private static readonly IReadOnlyList<Instruction> List = [.. new[]
    {
        "all creatures you control", "all nonland permanents you control", "all artifacts", "all lands you control",
    }.Select(words =>
    {
        var group = AffectedGroupFamily.ReadSweepGroup(words)
            ?? throw new InvalidOperationException($"The group '{words}' is not read.");
        return new Instruction($"untap {words}", null, _ => new EffectDef.Untap(group));
    })];

    private protected override IReadOnlyList<Instruction> Instructions => List;

    internal override string Id => "untap-group";

    internal override bool JoinsSteps => true;

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Untap all ", StringComparison.Ordinal);
}
