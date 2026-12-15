using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// CR 601.2b — what a player announces for the hybrid and Phyrexian symbols of
/// a cost: <paramref name="Mana"/>, the nonhybrid equivalent of those symbols,
/// and <paramref name="Life"/>, the life paid for the Phyrexian ones (CR
/// 107.4e-f). The total is then determined from the announced cost (CR
/// 601.2f). Asked where convoke meets such a cost (#3923): which symbols are
/// left as life and which mana a creature may pay follow from it.
/// </summary>
public sealed record AnnouncedSymbols(ManaCost Mana, int Life)
{
    /// <summary>Whether <paramref name="cost"/> has a symbol to announce.</summary>
    public static bool In(ManaCost cost) => cost.HybridPips.Count > 0 || cost.PhyrexianPips.Count > 0;

    /// <summary><paramref name="cost"/> with its hybrid and Phyrexian symbols
    /// replaced by the announced mana.</summary>
    public ManaCost Applied(ManaCost cost) => cost.WithSymbols(
        cost.PlainGeneric, cost.White, cost.Blue, cost.Black, cost.Red, cost.Green, [], [], []).Combine(Mana);

    /// <summary>Every different announcement for <paramref name="cost"/>: the
    /// least life first, then the least mana, then the earliest colours in
    /// WUBRG order. Symbols that can be swapped are counted once.</summary>
    public static IReadOnlyList<AnnouncedSymbols> Of(ManaCost cost)
    {
        ArgumentNullException.ThrowIfNull(cost);
        List<AnnouncedSymbols> announcements = [new(ManaCost.Zero, 0)];
        foreach (var pip in cost.HybridPips)
        {
            announcements = Each(announcements,
                [Half(pip, pip.Color1), Half(pip, pip.Color2)]);
        }
        for (var i = 0; i < cost.PhyrexianPips.Count; i++)
        {
            var partner = i < cost.PhyrexianPartners.Count ? cost.PhyrexianPartners[i] : ManaColor.Generic;
            var ways = new List<AnnouncedSymbols> { new(ManaCost.OneOf(cost.PhyrexianPips[i]), 0) };
            if (partner != ManaColor.Generic) ways.Add(new(ManaCost.OneOf(partner), 0));
            ways.Add(new(ManaCost.Zero, 2));
            announcements = Each(announcements, ways);
        }
        return announcements
            .OrderBy(a => a.Life)
            .ThenBy(a => a.Mana.TotalValue)
            .ThenByDescending(a => a.Mana.White).ThenByDescending(a => a.Mana.Blue)
            .ThenByDescending(a => a.Mana.Black).ThenByDescending(a => a.Mana.Red)
            .ThenByDescending(a => a.Mana.Green)
            .ToList();
    }

    private static AnnouncedSymbols Half(HybridPip pip, ManaColor half) => new(half switch
    {
        // CR 107.4e — {2/W} paid as {2}.
        ManaColor.Generic => ManaCost.Zero.AddGenericCost(Math.Max(1, pip.GenericAlternative)),
        ManaColor.Colorless => ManaCost.Parse("{C}"),
        _ => ManaCost.OneOf(half),
    }, 0);

    private static List<AnnouncedSymbols> Each(List<AnnouncedSymbols> so, IReadOnlyList<AnnouncedSymbols> ways) =>
        so.SelectMany(a => ways.Select(way => new AnnouncedSymbols(a.Mana.Combine(way.Mana), a.Life + way.Life)))
            .DistinctBy(a => (a.Mana.ToBraceString(), a.Life))
            .ToList();
}
