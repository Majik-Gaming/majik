using System.Globalization;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

public sealed partial class StaticBonusFamily
{
    // CR 702.21a, 122.1. The set is live: any kind of counter qualifies, and ward triggers when a spell targets.
    internal static StaticWardGrantDef? ReadCounterGroupWard(string text)
    {
        const string prefix = "Permanents you control with counters on them have ";
        if (!text.StartsWith(prefix, StringComparison.Ordinal) || !text.EndsWith('.')) return null;
        var ward = WardItem().Match(text[prefix.Length..^1]);
        return ward.Success && int.TryParse(ward.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var price)
            ? new(ObjectFilter.HasCounters() & ObjectFilter.YouControl, price) : null;
    }
}
