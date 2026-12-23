using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Return target creature to its owner's hand.": the one permanent chosen goes to its owner's hand if it is still
/// legal as the spell resolves (CR 400.3, 608.2b). The targets are a closed list.</summary>
internal sealed class ReturnToHandSpellRow : ListedSpellRow
{
    private static readonly IReadOnlyList<Instruction> List = [.. new[]
    {
        "target creature", "target creature or Vehicle", "target tapped creature", "target enchanted permanent",
        "target permanent", "target nonland permanent", "target permanent you control",
        "target creature or enchantment an opponent controls",
    }.Select(phrase => new Instruction($"return {phrase} to its owner's hand", Phrased(phrase),
        static slot => new EffectDef.ReturnTargetToOwnersHand(slot)))];

    private protected override IReadOnlyList<Instruction> Instructions => List;

    internal override string Id => "return-to-hand";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Return target ", StringComparison.Ordinal)
        && paragraph.EndsWith(" to its owner's hand.", StringComparison.Ordinal);
}
