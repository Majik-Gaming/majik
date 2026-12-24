using System.Collections.Concurrent;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Tokens;
using Majik.Core.Zones;

namespace Majik.TestSupport;

/// <summary>
/// CR 111.4, checked on every token a test's game creates: a token named only by subtypes ("Goblin", "Cat Soldier") is
/// named its own subtypes plus "Token", unless something prints that name. The source guard
/// (<c>TokenNameGuardTests</c>) reads the names makers write; this one sees a name built while the game runs. Any other
/// name is left to the source guard: tests name many tokens of their own.
/// </summary>
public static class TokenNames
{
    private static readonly ConcurrentDictionary<string, bool> Stated = new(StringComparer.Ordinal);

    /// <summary>Watch <paramref name="game"/>; <paramref name="report"/> gets each finding.</summary>
    public static void Observe(Game game, Action<string> report)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(report);
        game.Services.EventBus.SubscribeObserver(e =>
        {
            if (e is CardMovedEvent { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true, IsFaceDown: false } token }
                && Finding(token) is { } finding)
                report(finding);
        });
    }

    /// <summary>What is wrong with the name <paramref name="token"/> was created with, or null.</summary>
    public static string? Finding(Permanent token)
    {
        // CR 708.2a: a copy of a face-down permanent has no name; "Token" is what the engine shows for it.
        if (token.Name == "Token") return null;
        // CR 702.73a: a changeling is every creature type, and a copy of one is made with them all.
        if (token.Abilities.OfType<KeywordAbility>().Any(k => string.Equals(k.Keyword, Changeling.Keyword, StringComparison.OrdinalIgnoreCase)))
            return null;
        var subtypes = token.TokenDefinition is { } spec ? spec.Subtypes ?? [] : token.PrintedSubtypes;
        var unstated = TokenFactory.UnstatedName(subtypes);
        return subtypes.Count == 0 || token.Name == unstated || !NamesSubtypes(token.Name) || Stated.GetOrAdd(token.Name, IsStated)
            ? null
            : $"a token is named \"{token.Name}\", which nothing states; it is \"{unstated}\" (CR 111.4)";
    }

    private static bool NamesSubtypes(string name) =>
        name.Split(' ').All(word => word is "Token" or "token" || SubtypeNames.TryParse(word, out _));

    // A copy has a card's name (CR 707.2), a rule or a dungeon room gives some, and a card's text gives the rest:
    // "a token named X", "create X, a legendary ... token".
    private static bool IsStated(string name) =>
        EmbeddedCardRepository.Shared.GetByName(name) is not null
        || name is "The Atropal" || PredefinedToken.All.Any(t => t.StatedName == name)
        || EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, int.MaxValue).Any(card => card.OracleText is { } text
            && (text.Contains($"named {name}", StringComparison.Ordinal)
                || text.Contains($"reate {name}, a", StringComparison.Ordinal)));
}
