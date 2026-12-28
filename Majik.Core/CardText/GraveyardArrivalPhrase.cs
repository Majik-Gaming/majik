using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText;

/// <summary>Describes the current object in a graveyard by the move that put it there (CR 400.7).</summary>
internal static class GraveyardArrivalPhrase
{
    internal const string Singular = " that was put there from the battlefield this turn";
    internal const string Plural = " that were put there from the battlefield this turn";

    internal static ObjectFilter.GraveyardArrival? Take(ref string words, bool plural = false)
    {
        var ending = plural ? Plural : Singular;
        if (!words.EndsWith(ending, StringComparison.Ordinal)) return null;
        words = words[..^ending.Length];
        return new(ZoneType.Battlefield);
    }

    internal static string? Print(ObjectFilter filter, bool plural = false) =>
        filter is ObjectFilter.GraveyardArrival(ZoneType.Battlefield) ? plural ? Plural : Singular : null;
}
