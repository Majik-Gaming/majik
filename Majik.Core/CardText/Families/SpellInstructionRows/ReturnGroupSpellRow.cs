using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"Return all creatures to their owners' hands.": the group is picked as the spell resolves and returned at once,
/// each card to its owner (CR 400.3, 608.2c, 611.2c). The sentences are a closed list of the printed ones, since the cards
/// print "their owners' hands", "their owner's hand" and "its owner's hand" for the one instruction.</summary>
internal sealed class ReturnGroupSpellRow : SpellInstructionRow
{
    // The group's words and the ending each card prints.
    // The twelve printed sentences: the group and whether the card prints the singular owner.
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
        paragraph.StartsWith("Return all ", StringComparison.Ordinal);

    internal override EffectDef? Read(Phrase words, IGrammar grammar)
    {
        foreach (var (printed, group) in List)
            if (printed == words.Text) return new EffectDef.ReturnToOwnersHand(group);
        return null;
    }

    internal override bool Accepts(SpellDef spell) =>
        spell is { Targets.Count: 0, Effect: EffectDef.ReturnToOwnersHand { Who: Affected.Each group } }
        && List.Any(row => row.Group == group);

    internal override string Render(SpellDef spell) =>
        List.First(row => row.Group == (Affected.Each)((EffectDef.ReturnToOwnersHand)spell.Effect).Who).Words;
}
