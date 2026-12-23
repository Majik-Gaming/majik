using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>
/// The closed list of the parts of a flashback cost that are not mana (CR 702.34a, 601.2b, 601.2h): the shared cost
/// records, and for each the words that print it. The additional cost the cast pays is <c>CostDef.AsAdditionalCost</c>. A part with no row leaves
/// the line unread, so the flashback is never offered for less than its cost.
/// </summary>
internal static partial class FlashbackCostRows
{
    [GeneratedRegex(@"^Pay (?<amount>[1-9]\d?) life$")]
    private static partial Regex Life();

    [GeneratedRegex(@"^Sacrifice (?<count>two|three|four|five|six|seven|eight|nine|ten) (?<noun>[A-Za-z]+)$")]
    private static partial Regex SacrificeSeveral();

    internal static readonly IReadOnlyList<FlashbackCostRow> All =
    [
        new("life",
            static (part, _) => Life().Match(part) is { Success: true } m
                ? new CostDef.Life(int.Parse(m.Groups["amount"].Value, CultureInfo.InvariantCulture))
                : null,
            static cost => cost is CostDef.Life { Amount: > 0 } life
                ? $"Pay {DefinitionLiterals.Number(life.Amount)} life"
                : null),
        new("sacrifice",
            static (part, card) => ReadSacrifice(part, card),
            static cost => cost is CostDef.Sacrifice { Group: null } sacrifice ? "Sacrifice " + sacrifice.Noun : null),
        new("tap-permanents",
            static (part, card) => part.StartsWith("Tap ", StringComparison.Ordinal)
                ? Grammar.Engine.Start(card).Read<CostDef.TapPermanents>(NodeKind.Cost, new Phrase(part, card))
                    is { ExcludeSource: false } tap ? tap : null
                : null,
            static cost => cost is CostDef.TapPermanents { ExcludeSource: false } tap ? "Tap " + tap.Object : null),
        new("discard",
            static (part, _) => part == "Discard a card" ? new CostDef.Discard(1) : null,
            static cost => cost is CostDef.Discard { Count: 1, Filter: null, Group: null } ? "Discard a card" : null),
    ];

    /// <summary>The cost <paramref name="part"/> says, or null when no row reads it.</summary>
    internal static CostDef? Read(string part, CardEntity card)
    {
        foreach (var row in All)
            if (row.Read(part, card) is { } cost) return cost;
        return null;
    }

    /// <summary>The printed words of <paramref name="cost"/>, or null when it has no row.</summary>
    internal static string? Print(CostDef cost)
    {
        foreach (var row in All)
            if (row.Print(cost) is { } printed) return printed;
        return null;
    }

    // One permanent is read by the shared cost family; "three creatures" by its count and noun.
    private static CostDef.Sacrifice? ReadSacrifice(string part, CardEntity card)
    {
        if (!part.StartsWith("Sacrifice ", StringComparison.Ordinal)) return null;
        if (SacrificeSeveral().Match(part) is { Success: true } m)
        {
            var count = Array.IndexOf(CostDef.TapPermanents.CountWords, m.Groups["count"].Value) + 1;
            return PermanentNoun.Parse(m.Groups["noun"].Value) is { } noun && noun.AgreesWith(count)
                ? new CostDef.Sacrifice(noun.ToFilter(), count, part["Sacrifice ".Length..])
                : null;
        }

        return Grammar.Engine.Start(card).Read<CostDef.Sacrifice>(NodeKind.Cost, new Phrase(part, card));
    }
}

/// <summary>One part of a flashback cost: its name, its words read and printed.</summary>
internal sealed record FlashbackCostRow(string Name, Func<string, CardEntity, CostDef?> Read, Func<CostDef, string?> Print);
