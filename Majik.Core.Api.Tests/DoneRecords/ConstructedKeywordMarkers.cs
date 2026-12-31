using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Keywords;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>Compares each printed keyword occurrence to its own constructed marker (CR 113.2c, 702).</summary>
internal static class ConstructedKeywordMarkers
{
    private static readonly HashSet<string> Plain = new(StringComparer.OrdinalIgnoreCase)
    {
        "Flying", "First strike", "Double strike", "Deathtouch", "Haste", "Hexproof", "Indestructible", "Lifelink",
        "Menace", "Reach", "Trample", "Vigilance", "Defender", "Flash", "Infect", "Wither", "Toxic", "Unleash",
        "Fear", "Intimidate", "Shadow", "Horsemanship", "Skulk", "Shroud",
        "Riot", Rebound.Keyword, AscendRules.Keyword, SpeedRules.Start,
    };

    // CR 702.14: a concrete landwalk marker is itself the installed static restriction.
    internal static bool IsPlain(string keyword) => Plain.Contains(keyword) || Landwalk.Find(keyword) is not null;

    internal static bool IsOwn(KeywordAbility marker, Card card, string keyword) =>
        string.Equals(marker.Keyword, keyword, StringComparison.OrdinalIgnoreCase)
        // CR 702.88a, 702.131a. These rules read only the typed markers.
        && (!marker.FromCardData || !string.Equals(keyword, AscendRules.Keyword, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(keyword, Rebound.Keyword, StringComparison.OrdinalIgnoreCase))
        && ReferenceEquals(marker.Source, card) && ReferenceEquals(marker.Controller, card.Owner);

    internal static KeywordAbility? Find(IEnumerable<IAbility> abilities, ICollection<IAbility> consumed, Card card,
        int side, SectionGate? gate, string keyword, int? value, string? parameter)
    {
        var matches = abilities.OfType<KeywordAbility>().Where(marker => !consumed.Contains(marker)
            && IsOwn(marker, card, keyword) && marker.Arg == value
            && ConstructedTriggers.FaceOfAbility(card, marker) == side && card.PrintedSectionGate(marker) == gate);
        if (parameter is null) return matches.FirstOrDefault();
        // Prefer the printed price. Older markers may store a generic price in Arg alone.
        return matches.FirstOrDefault(marker => marker.Parameter == parameter)
            ?? (value is null ? null : matches.FirstOrDefault(marker => marker.Parameter is null))
            ?? matches.FirstOrDefault();
    }

    // CR 711.2. The child is installed under its own symbol even when its bearer has no level counters.
    internal static KeywordAbility? FindLevelBand(IEnumerable<IAbility> abilities, ICollection<IAbility> consumed,
        Card card, int side, int minimum, int maximum, string keyword, int? value, string? parameter)
    {
        var gate = ObjectFilter.SourceHasCounters(CounterType.Level, minimum, maximum);
        foreach (var grant in abilities.OfType<ConditionalSelfGrant>())
            if (grant.IsUnderOwnSymbol && grant.ConditionFilter == gate && ConstructedTriggers.FaceOfAbility(card, grant) == side
                && grant.Ability is KeywordAbility marker && !consumed.Contains(marker) && IsOwn(marker, card, keyword)
                && marker.Arg == value && (parameter is null || marker.Parameter == parameter))
                return marker;
        return null;
    }
}
