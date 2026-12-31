using Majik.Core.Costs;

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
            switch (cost)
            {
                case KickerAdditionalCost: first = 1; break;
                case MultikickerAdditionalCost multi: first = multi.Times; break;
                case KickerPayment { Index: 0 } kicker: first = kicker.Times; break;
                case KickerPayment { Index: 1 } kicker: second = kicker.Times; break;
            }
        }
        return new(first, second);
    }
}
