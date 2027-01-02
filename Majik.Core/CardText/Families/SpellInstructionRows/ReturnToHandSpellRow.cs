using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Return target creature to its owner's hand.": each permanent chosen goes to its owner's hand if it is still
/// legal as the spell resolves (CR 400.3, 608.2b). The targets are a closed list.</summary>
internal sealed class ReturnToHandSpellRow : ListedSpellRow
{
    private const string One = " to its owner's hand";
    private const string Many = " to their owners' hands";

    private static readonly IReadOnlyList<Instruction> List = [.. new[]
    {
        "target creature", "target creature or Vehicle", "target tapped creature", "target enchanted permanent",
        "target permanent", "target nonland permanent", "target permanent you control",
        "target creature or enchantment an opponent controls", "target artifact", "two target creatures",
        "up to two target creatures", "up to three target creatures", "up to three target creatures and/or enchantments",
        "up to three target artifacts and/or creatures", "one or two target nonland permanents",
    }.Select(phrase => Of(phrase, Phrased(phrase))),
        Of("X target nonland permanents", Phrased("X target nonland permanents", exactX: true))];

    private static Instruction Of(string phrase, Targeting.TargetSpec target) => new(
        $"return {phrase}{(target.Max == 1 ? One : Many)}", target,
        target.Max == 1
            ? static slot => new EffectDef.ReturnToOwnersHand(new Affected.Target(slot))
            : static slot => new EffectDef.ReturnToOwnersHand(new Affected.Target(slot, Distributive: true)));

    private protected override IReadOnlyList<Instruction> Instructions => List;

    internal override string Id => "return-to-hand";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Return ", StringComparison.Ordinal) && paragraph.Contains("target ", StringComparison.Ordinal)
        && (paragraph.EndsWith(One + ".", StringComparison.Ordinal) || paragraph.EndsWith(Many + ".", StringComparison.Ordinal));
}
