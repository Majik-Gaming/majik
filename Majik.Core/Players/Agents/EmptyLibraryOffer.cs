using System.Text.RegularExpressions;
using Majik.Core.Decisions;

namespace Majik.Core.Players.Agents;

/// <summary>An offer to draw more cards than the player's library holds, which a bot turns down: the player who
/// tries to loses the game (CR 121.4, 704.5b).</summary>
internal static partial class EmptyLibraryOffer
{
    private static readonly string[] Words = ["one", "two", "three", "four", "five", "six", "seven"];

    internal static bool Loses(YesNo offer)
    {
        if (offer.Context.Prompt is not { } question || Drawn().Match(question) is not { Success: true } draw) return false;
        var word = draw.Groups["count"].Value;
        var count = int.TryParse(word, out var number) ? number
            : Math.Max(1, Array.FindIndex(Words, name => name.Equals(word, StringComparison.OrdinalIgnoreCase)) + 1);
        return count > offer.For.Zones.Library.CardsView.Count
            && offer.For.Replacements?.SavesFromEmptyLibrary(offer.For) != true
            && offer.For.Replacements?.Prohibits(new Effects.DrawCardIntent(offer.For)) != true;
    }

    // Only the player's own draw: not one by somebody named before it, nor one after a shuffle refills the library.
    [GeneratedRegex(@"^(?!.*\b(?:have|shuffle|opponents?|players?)\b).*?\bdraw (?<count>\w+) cards?\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Drawn();
}
