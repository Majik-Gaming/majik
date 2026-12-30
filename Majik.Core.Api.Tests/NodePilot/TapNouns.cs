using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.NodePilot;

/// <summary>
/// The printed nouns of "Tap ... untapped ... you control" as the proofs read them, spelled out here and not taken from the
/// engine's noun: what a permanent must be, a permanent that is it, and the noun in the other number.
/// </summary>
internal static class TapNouns
{
    private static readonly Dictionary<string, string> Irregular = new(StringComparer.Ordinal)
    {
        ["Ally"] = "Allies", ["Elf"] = "Elves", ["Dwarf"] = "Dwarves", ["Wolf"] = "Wolves", ["Werewolf"] = "Werewolves",
    };

    private static readonly HashSet<string> Invariant = new(["Merfolk", "Myr", "Kithkin"], StringComparer.Ordinal);

    private static readonly string[] Colors = ["white", "blue", "black", "red", "green"];

    private static IReadOnlySet<CardSubtype> LandSubtypes => Majik.Core.Cards.Types.LandSubtypes.All;
    private static IReadOnlySet<CardSubtype> ArtifactSubtypes => Majik.Core.Cards.Types.ArtifactSubtypes.All;

    /// <summary>Whether the printed noun names <paramref name="permanent"/>: every word of one of its alternatives holds.</summary>
    internal static bool Names(string noun, Permanent permanent) => Alternatives(noun).Any(words => words.All(word => word switch
    {
        "token" or "tokens" => permanent.IsToken,
        "nontoken" => !permanent.IsToken,
        "permanent" or "permanents" => true,
        "untapped" => !permanent.IsTapped,
        "legendary" => permanent.HasSupertype(CardSupertype.Legendary),
        "snow" => permanent.HasSupertype(CardSupertype.Snow),
        _ when Colors.Contains(word) => CardColors.GetColors(permanent).Contains(Enum.Parse<ManaColor>(word, ignoreCase: true)),
        _ when Type(word) is { } type => permanent.HasType(type),
        _ when word.StartsWith("non-", StringComparison.Ordinal) => !permanent.HasSubtype(Subtype(word[4..])),
        _ => permanent.HasSubtype(Subtype(word)),
    }));

    /// <summary>A permanent the noun names; alternatives take turns, so "artifacts and/or creatures" gets one of each.</summary>
    internal static Permanent Fodder(TestGame game, Player seat, string noun, int index, bool startingToken = false)
    {
        var alternatives = Alternatives(noun);
        var words = alternatives[index % alternatives.Count];
        var name = $"Fodder {index}";
        var color = words.FirstOrDefault(Colors.Contains);
        var mana = color switch { "white" => "{W}", "blue" => "{U}", "black" => "{B}", "red" => "{R}", "green" => "{G}", _ => "{1}" };
        var types = words.Select(Type).OfType<CardType>().ToList();
        var subtypes = words.Where(word => !Colors.Contains(word) && Type(word) is null
            && !word.StartsWith("non-", StringComparison.Ordinal)
            && word is not ("token" or "tokens" or "nontoken" or "permanent" or "permanents" or "legendary" or "snow" or "untapped"))
            .Select(Subtype).ToArray();
        var creature = types.Contains(CardType.Creature)
            || subtypes.Any(s => !LandSubtypes.Contains(s) && !ArtifactSubtypes.Contains(s));
        var land = types.Contains(CardType.Land) || subtypes.Any(LandSubtypes.Contains);
        var definition = creature ? CardDefinition.Creature(name, mana, 1, 1)
            : land ? CardDefinition.Land(name)
            : types.Contains(CardType.Planeswalker) ? CardDefinition.Planeswalker(name, mana, 2)
            : types.Contains(CardType.Enchantment) ? CardDefinition.Enchantment(name, mana)
            : CardDefinition.Artifact(name, mana);
        if (creature && types.Contains(CardType.Artifact)) definition.WithType(CardType.Artifact);
        if (subtypes.Length > 0) definition.WithSubtypes(subtypes);
        if (words.Contains("legendary")) definition.WithSupertype(CardSupertype.Legendary);
        if (words.Contains("snow")) definition.WithSupertype(CardSupertype.Snow);
        var made = (Permanent)DefinitionBuild.Build(definition.Build(), seat);
        var token = words.Any(word => word is "token" or "tokens");
        if (token && startingToken) made.MarkAsToken();
        game.Place(seat, made);
        if (made is Planeswalker walker && walker.Loyalty == 0) walker.AddLoyalty(2);
        return token && !startingToken
            ? TokenFactory.CreateCopies(made, seat, 1, game.Services.Zones).Single()
            : made;
    }

    /// <summary>The noun in the other number: the last word of each alternative changes.</summary>
    internal static string Number(string noun, bool plural) => string.Join(" or ",
        Split(noun).Select(words => string.Join(' ', words.Select((word, i) =>
            i < words.Length - 1 || Invariant.Contains(word) || Colors.Contains(word) ? word
            : plural ? Plural(Singular(word)) : Singular(word)))));

    private static List<string[]> Split(string noun) =>
        [.. noun.Split([" and/or ", " or "], StringSplitOptions.RemoveEmptyEntries).Select(part => part.Split(' '))];

    // "white and/or blue creatures" is a creature of either color.
    private static List<string[]> Alternatives(string noun)
    {
        var split = Split(noun);
        if (split is [[var first], [var second, .. var rest]] && Colors.Contains(first) && Colors.Contains(second))
            return [[first, .. rest], [second, .. rest]];
        return split;
    }

    private static string Plural(string singular) =>
        Irregular.TryGetValue(singular, out var plural) ? plural : singular + "s";

    private static string Singular(string word)
    {
        if (Irregular.FirstOrDefault(pair => pair.Value == word).Key is { } one) return one;
        if (Enum.TryParse<CardSubtype>(word, out _) || !word.EndsWith('s')) return word;
        return word[..^1];
    }

    private static CardType? Type(string word) => Singular(word) switch
    {
        "artifact" => CardType.Artifact,
        "creature" => CardType.Creature,
        "land" => CardType.Land,
        "enchantment" => CardType.Enchantment,
        "planeswalker" => CardType.Planeswalker,
        _ => null,
    };

    private static CardSubtype Subtype(string word) => Enum.TryParse<CardSubtype>(Singular(word), out var subtype)
        ? subtype : throw new ArgumentException($"Nothing stands for '{word}'.", nameof(word));
}
