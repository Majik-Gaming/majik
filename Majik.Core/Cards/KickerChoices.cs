using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.Cards;

/// <summary>CR 601.2b, 702.33d and 707.10. How often each linked kicker was announced.</summary>
internal readonly record struct KickerChoices(int First, int Second = 0)
{
    internal int Total => First + Second;

    internal int At(int index) => index == 0 ? First : index == 1 ? Second : 0;

    internal static KickerChoices Of(IReadOnlyList<IAdditionalCost>? costs)
    {
        if (costs is null) return default;
        var first = 0;
        var second = 0;
        foreach (var cost in costs)
        {
            if (LinkedCastChoice.Of(cost) is not { Kind: OptionalPriceKind.Kicker } kicker) continue;
            if (kicker.Index == 0) first = kicker.Times;
            else if (kicker.Index == 1) second = kicker.Times;
        }
        return new(first, second);
    }
}
