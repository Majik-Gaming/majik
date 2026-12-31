using System.Collections.Frozen;
using System.Collections.Immutable;
using static Majik.Core.Abilities.KeywordGrants.Use;

namespace Majik.Core.Abilities;

/// <summary>Keyword names shared by the grant readers and the bot's recipient evaluation (CR 613.1f).
/// Each reader admits the forms its enclosing instruction can build and print.</summary>
internal static class KeywordGrants
{
    [Flags]
    internal enum Use
    {
        Plain = 1,
        Self = 2,
        Turn = 4,
        Helpful = 8,
        CombatTrick = 16,

        /// <summary>It acts only as blocks are declared (CR 509.1b, 702.25a), so a grant after that does nothing.</summary>
        BeforeBlocks = 32,

        /// <summary>A static line can grant this keyword with its rules behavior in layer 6.</summary>
        Static = 64,
    }

    private static readonly FrozenDictionary<string, Use> ByName = new Dictionary<string, Use>(StringComparer.Ordinal)
    {
        ["Deathtouch"] = Plain | Self | Turn | Helpful | CombatTrick,
        ["Defender"] = Plain,
        ["Double strike"] = Plain | Self | Turn | Helpful | CombatTrick,
        ["Exalted"] = Static | Helpful,
        ["Fear"] = Plain | Self | Turn | Helpful | BeforeBlocks,
        ["First strike"] = Plain | Self | Turn | Helpful | CombatTrick,
        ["Flanking"] = Plain | Self | Turn | Helpful | BeforeBlocks | Static,
        ["Flying"] = Plain | Self | Turn | Helpful | CombatTrick | BeforeBlocks,
        ["Forestwalk"] = Plain | Helpful,
        ["Haste"] = Plain | Self | Turn | Helpful | CombatTrick,
        ["Hexproof"] = Plain | Self | Turn | Helpful,
        ["Horsemanship"] = Plain | Self | Turn | Helpful | BeforeBlocks,
        ["Indestructible"] = Plain | Self | Turn | Helpful,
        ["Infect"] = Plain | Self | Helpful,
        ["Intimidate"] = Plain | Turn | Helpful | BeforeBlocks,
        ["Islandwalk"] = Plain | Self | Helpful,
        ["Landwalk"] = Helpful,
        ["Lifelink"] = Plain | Self | Turn | Helpful | CombatTrick,
        ["Melee"] = Plain | Helpful | Static,
        ["Menace"] = Plain | Self | Turn | Helpful | CombatTrick | BeforeBlocks,
        ["Mountainwalk"] = Plain | Self | Helpful,
        ["Myriad"] = Static | Helpful,
        ["Persist"] = Static | Helpful,
        ["Plainswalk"] = Plain | Helpful,
        ["Protection"] = Helpful,
        ["Protection from red"] = Self | Helpful,
        ["Prowess"] = Static | Helpful,
        ["Rampage"] = Helpful,
        ["Reach"] = Plain | Self | Turn | Helpful | CombatTrick,
        ["Shadow"] = Plain | Self | Turn | Helpful | BeforeBlocks,
        ["Shroud"] = Plain | Self | Turn | Helpful,
        ["Skulk"] = Plain | Self | Turn | Helpful | BeforeBlocks,
        ["Swampwalk"] = Plain | Helpful,
        ["Trample"] = Plain | Self | Turn | Helpful | CombatTrick,
        ["Vigilance"] = Plain | Self | Turn | Helpful | CombatTrick,
        ["Wither"] = Plain | Helpful,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    internal static ImmutableArray<string> Names(Use use) =>
        [.. ByName.Where(entry => (entry.Value & use) != 0).Select(entry => entry.Key).Order(StringComparer.Ordinal)];

    internal static bool Has(string name, Use use) => (ByName.GetValueOrDefault(name) & use) != 0;

    private static readonly FrozenSet<string> PlainNames =
        Names(Plain).Select(name => name.ToLowerInvariant()).ToFrozenSet(StringComparer.Ordinal);

    internal static bool IsPlain(string lower) => PlainNames.Contains(lower);
}
