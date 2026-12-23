using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Tap up to two target creatures.": every chosen permanent still legal as the spell resolves becomes tapped, at
/// once (CR 115.1a, 608.2b, 701.26a). The targets are a closed list.</summary>
internal sealed class TapSpellRow : ListedSpellRow
{
    private static readonly IReadOnlyList<Instruction> List = [.. new[]
    {
        "target creature", "up to two target creatures", "up to three target creatures",
        "up to three target creatures without flying",
    }.Select(phrase => Of(phrase, Phrased(phrase)))];

    private static Instruction Of(string phrase, TargetSpec target) => new($"tap {phrase}", target,
        target.Max == 1
            ? static slot => new EffectDef.Tap(new Affected.Target(slot))
            : static slot => new EffectDef.Tap(new Affected.Target(slot, Distributive: true)));

    private protected override IReadOnlyList<Instruction> Instructions => List;

    internal override string Id => "tap";

    internal override bool Candidate(string paragraph) => paragraph.StartsWith("Tap ", StringComparison.Ordinal);
}
