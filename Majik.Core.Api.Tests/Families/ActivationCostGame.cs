using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Services;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The costs of an activated line, read from its words, and the board each needs to be paid (CR 602.2b): what the
/// games of the activation families that take <see cref="Majik.Core.CardText.Families.ActivationCostRows"/>'s further rows
/// share.</summary>
internal static partial class ActivationCostGame
{
    /// <summary>The X a game announces (CR 107.3a).</summary>
    internal const int X = 3;

    [GeneratedRegex(@"^Remove (?<n>a|an|two|three|four|five) (?<counter>\+1/\+1|-1/-1|blood|oil|charge|blaze|spore|ki|page|supply|brick|book|story|devotion|corpse) counters? from ")]
    internal static partial Regex Removing();

    [GeneratedRegex(@"^Put (?<n>a|an|two|three|four|five) (?<counter>blood|oil|page|soul|verse) counters? on ")]
    internal static partial Regex Placing();

    [GeneratedRegex(@"^Sacrifice (?:a|an|another) (?<noun>.+)$")]
    internal static partial Regex SacrificingOther();

    internal static bool SacrificesSource(IReadOnlyList<string> costs) => costs.Any(cost =>
        cost.StartsWith("Sacrifice ", StringComparison.Ordinal) && !SacrificingOther().IsMatch(cost));

    internal static string? FodderNoun(IReadOnlyList<string> costs) => costs.Select(cost => SacrificingOther().Match(cost))
        .FirstOrDefault(m => m.Success)?.Groups["noun"].Value;

    /// <summary>The mana of the costs, X paid as <see cref="X"/>.</summary>
    internal static string Mana(IReadOnlyList<string> costs) =>
        string.Concat(costs.Where(c => c.StartsWith('{') && c != "{T}")).Replace("{X}", $"{{{X}}}", StringComparison.Ordinal);

    internal static Permanent Typed(TestGame game, Player player, CardSubtype subtype)
    {
        var definition = CardDefinition.Creature($"Sample {subtype}", "{1}", 2, 2).WithSubtype(subtype);
        return game.Place(player, (Permanent)DefinitionBuild.Build(definition.Build(), player));
    }

    /// <summary>The permanent the other sacrifice cost takes: a new one, so it is not the target.</summary>
    internal static Permanent Fodder(TestGame game, Player you, string noun) => noun switch
    {
        "creature" or "artifact or creature" or "nonland permanent" => (Permanent)game.Place(you, "Grizzly Bears"),
        "creature with defender" => (Permanent)game.Place(you, "Wall of Stone"),
        "artifact" => (Permanent)game.Place(you, "Mind Stone"),
        "land" => (Permanent)game.Place(you, "Forest"),
        "Forest" or "Mountain" => (Permanent)game.Place(you, noun),
        "enchantment" => (Permanent)game.Place(you, "Glorious Anthem"),
        _ => Typed(game, you, Enum.Parse<CardSubtype>(noun)),
    };

    internal static CounterType CounterOf(string word) => word switch
    {
        "+1/+1" => CounterType.PlusOnePlusOne,
        "-1/-1" => CounterType.MinusOneMinusOne,
        "blood" => CounterType.Blood,
        "oil" => CounterType.Oil,
        "blaze" => CounterType.Blaze,
        "spore" => CounterType.Spore,
        "ki" => CounterType.Ki,
        "page" => CounterType.Page,
        "soul" => CounterType.Soul,
        "verse" => CounterType.Verse,
        "supply" => CounterType.Supply,
        "brick" => CounterType.Brick,
        "book" => CounterType.Book,
        "story" => CounterType.Story,
        "fuse" => CounterType.Fuse,
        "devotion" => CounterType.Devotion,
        "corpse" => CounterType.Corpse,
        _ => CounterType.Charge,
    };

    private static int Number(string word) => word switch { "a" or "an" => 1, "two" => 2, "three" => 3, "four" => 4, _ => 5 };

    /// <summary>The counters the source must have to pay: one more than it removes, so that paying shows.</summary>
    internal static void Stock(Permanent source, IReadOnlyList<string> costs)
    {
        foreach (var cost in costs)
            if (Removing().Match(cost) is { Success: true } remove)
            {
                var kind = CounterOf(remove.Groups["counter"].Value);
                var change = Number(remove.Groups["n"].Value) + 1 - source.Counters.Count(kind);
                if (change > 0) CountersService.Add(source, kind, change);
                if (change < 0) source.Counters.Remove(kind, -change);
            }
    }
}
