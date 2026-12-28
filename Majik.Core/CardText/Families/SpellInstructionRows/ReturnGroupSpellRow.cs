using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Return all creatures to their owners' hands.": the group is picked as the spell resolves and returned at once,
/// each card to its owner (CR 400.3, 608.2c, 611.2c). Distributive groups use the shared sweep phrase and singular
/// owner wording.</summary>
internal sealed class ReturnGroupSpellRow : SpellInstructionRow
{
    private const string DistributivePrefix = "return each ";
    private const string DistributiveSuffix = " to its owner's hand";

    // The printed "return all" sentences: the group and whether the card prints the singular owner.
    private static readonly IReadOnlyList<(string Words, Affected.Each Group)> List = [.. new (string Group, bool Singular)[]
    {
        ("all attacking creatures", true),
        ("all nonland permanents", false),
        ("all nonland permanents with mana value X or less", false),
        ("all creatures", false),
        ("all green permanents", false),
        ("all nonblue creatures", false),
        ("all creatures you control", true),
        ("all artifacts", false),
        ("all artifacts and enchantments", false),
        ("all artifacts you control", true),
        ("all lands", false),
        ("all permanents", false),
    }.Select(row => ($"return {row.Group} to {(row.Singular ? "their owner's hand" : "their owners' hands")}", Group(row.Group)))];

    private static Affected.Each Group(string words) =>
        AffectedGroupFamily.ReadSweepGroup(words)
        ?? throw new InvalidOperationException($"The group '{words}' is not read.");

    internal override string Id => "return-group";

    internal override bool Candidate(string paragraph) =>
        paragraph.StartsWith("Return all ", StringComparison.Ordinal)
        || paragraph.StartsWith("Return each ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar) =>
        ReadGroup(words) is { } group ? new EffectDef.ReturnToOwnersHand(group) : null;

    private static Affected.Each? ReadGroup(Phrase words) =>
        words.Text.StartsWith(DistributivePrefix, StringComparison.Ordinal)
        && words.Text.EndsWith(DistributiveSuffix, StringComparison.Ordinal)
        && words.Text.Length > DistributivePrefix.Length + DistributiveSuffix.Length
            ? AffectedGroupFamily.ReadSweepGroup(words.Text["return ".Length..^DistributiveSuffix.Length], words.Card)
            : List.FirstOrDefault(row => row.Words == words.Text).Group;

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.ReturnToOwnersHand { Who: Affected.Each group } }
        && PrintGroup(group) is not null;

    internal override string? Render(SpellDef spell) =>
        PrintGroup((Affected.Each)((EffectDef.ReturnToOwnersHand)spell.Effect).Who);

    private static string? PrintGroup(Affected.Each group) =>
        group.Distributive && AffectedGroupFamily.PrintSweepGroup(group) is { } words
            ? $"return {words}{DistributiveSuffix}"
            : List.FirstOrDefault(row => row.Group == group).Words;
}
