using Majik.Core.Definitions;

namespace Majik.Core.Costs;

/// <summary>An announced instance of a printed price and its payment count (CR 601.2b, 607.1).</summary>
internal readonly record struct LinkedCastChoice(OptionalPriceKind Kind, int Index, int Times)
{
    internal static LinkedCastChoice? Of(IAdditionalCost cost) => cost switch
    {
        KickerPayment kicker => new(OptionalPriceKind.Kicker, kicker.Index, kicker.Times),
        MultikickerAdditionalCost multi => new(OptionalPriceKind.Kicker, 0, multi.Times),
        KickerAdditionalCost => new(OptionalPriceKind.Kicker, 0, 1),
        OptionalCastPayment paid => new(paid.Price.Kind, 0, paid.Times),
        BargainAdditionalCost => new(OptionalPriceKind.Bargain, 0, 1),
        _ => null,
    };

    internal static bool Has(IReadOnlyList<IAdditionalCost>? costs, OptionalPriceKind kind) => Count(costs, kind) > 0;

    internal static bool WasPaid(Spells.Spell spell, OptionalPriceKind kind) =>
        kind == OptionalPriceKind.Kicker ? spell.WasKicked : spell.Program?.Paid(kind) == true;

    internal static int Count(IReadOnlyList<IAdditionalCost>? costs, OptionalPriceKind kind)
    {
        if (costs is not null)
            for (var i = 0; i < costs.Count; i++)
                if (Of(costs[i]) is { Times: > 0 } choice && choice.Kind == kind) return choice.Times;
        return 0;
    }
}
