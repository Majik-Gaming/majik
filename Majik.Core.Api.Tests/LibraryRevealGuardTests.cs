using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.GeneratedDefinitions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Rule 701.20a, for the whole pool: every playable card that prints a reveal of library cards is played in the
/// scripted games of <see cref="RouteComparison"/> (two and four seats). A card that leaves a library for a hand
/// without being drawn must have been revealed; for a card that reveals from the top, one that leaves for anywhere
/// must. A card no game makes reveal anything is proved by a row of <see cref="LibraryRevealInAGameTests"/> or named
/// in <see cref="ProvedElsewhere"/>.
/// </summary>
[Trait("Category", "Guard")]
[WholeCards.OwnCardRows("that no card leaves a library unrevealed (Rule 701.20a)")]
public sealed partial class LibraryRevealGuardTests
{
    // What every tutor of the pool may look for.
    private static readonly string[] Found =
        ["Plains", "Goblin Piker", "Bonesplitter", "Pacifism", "Sol Ring", "Elvish Mystic", "Craw Wurm", "Ulamog's Crusher",
         "Isamaru, Hound of Konda", "Lightning Bolt", "Divination", "Forest", "Island", "Swamp", "Mountain", "Grizzly Bears",
         "Ornithopter", "Shivan Dragon", "The Underworld Cookbook", "Mind Stone", "Suntail Hawk", "Forest", "Plains",
         "Island", "Swamp", "Mountain", "Raging Goblin", "Llanowar Elves", "Nimble Hobbit", "Seat of the Synod", "Bog Initiate"];

    // Playable cards no scripted game makes reveal, each proved by a game of its own.
    private static readonly Dictionary<string, string> ProvedElsewhere = new(StringComparer.Ordinal)
    {
        // The Map token's ability explores (Rule 701.44a); ExploreAction is the one path for it.
        ["Cartographer's Companion"] = "explore: LootExplorerInAGameTests",
        ["Get Lost"] = "explore: LootExplorerInAGameTests",
        ["Sentinel of the Nameless City"] = "explore: LootExplorerInAGameTests",
        ["Spyglass Siren"] = "explore: LootExplorerInAGameTests",
        ["Waterwind Scout"] = "explore: LootExplorerInAGameTests",
        ["Herald's Horn"] = "LinkedCreatureTypeLibraryInAGameTests",
        ["Glimpse of Tomorrow"] = "suspended: FactorySpellsInAGameTests",
        ["Vendilion Clique"] = "reveals from a hand",
    };

    [GeneratedRegex(@"\breveals? (the top|cards? from the top)|from the top of (your|their) library until|reveal (the|their) top",
        RegexOptions.IgnoreCase)]
    private static partial Regex FromTheTop();

    // A reveal of library cards: not of a hand, and not a card that only plays with its top card shown.
    [GeneratedRegex(@"\breveal[^.]*\b(from the top|the top|from among|librar)|\breveal (it|them|that card|those cards)\b|search (your|their) library[^.]*\breveal",
        RegexOptions.IgnoreCase)]
    private static partial Regex LibraryReveal();

    [GeneratedRegex(@"\bexplores?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Explore();

    private static bool Reveals(string text) => LibraryReveal().IsMatch(text)
        || text.Split('\n').Any(line =>
        {
            var comma = line.IndexOf(',');
            return Explore().IsMatch(line.StartsWith("Whenever ", StringComparison.Ordinal) && comma >= 0
                ? line[(comma + 1)..] : line);
        });

    public static TheoryData<string> Cards()
    {
        var data = new TheoryData<string>();
        foreach (var row in EmbeddedCardRepository.Shared.SearchWithRules()
                     .Where(card => card.OracleText is { } text && Reveals(text))
                     .OrderBy(card => card.Name, StringComparer.Ordinal))
            data.Add(row.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task NoCardLeavesALibraryUnrevealed(string card)
    {
        var text = EmbeddedCardRepository.Shared.GetByName(card)!.OracleText!;
        var fromTheTop = FromTheTop().IsMatch(text);
        var reveals = 0;
        var silent = new SortedSet<string>(StringComparer.Ordinal);

        var candidates = Found.Concat(Families.QualifiedLibrarySearchObserver.LibraryWitnesses(text, revealOnly: true)).ToArray();
        await RouteComparison.PlayAsync(card, null, candidates, game =>
        {
            var inLibraries = game.Players.SelectMany(p => p.Zones.Library.GetCards()).ToList();
            var shown = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
            var drawn = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
            game.Services.EventBus.Subscribe<CardRevealedEvent>(e =>
            {
                if (e.From != ZoneType.Library) return;
                shown.Add(e.Card);
                reveals++;
            });
            game.Services.EventBus.Subscribe<CardDrawnEvent>(e => drawn.Add(e.Card));
            return () =>
            {
                foreach (var gone in inLibraries.Where(c => c.Zone == ZoneType.Hand || (fromTheTop && c.Zone != ZoneType.Library)))
                    if (!shown.Contains(gone) && !drawn.Contains(gone)) silent.Add($"{gone.Name} to the {gone.Zone}");
            };
        });

        silent.Should().BeEmpty($"{card} prints a reveal: {text}");
        if (reveals == 0)
            (LibraryRevealInAGameTests.Proves(card) || ProvedElsewhere.ContainsKey(card)).Should().BeTrue(
                $"no game made {card} reveal anything, so it needs a game of its own: {text}");
    }
}
