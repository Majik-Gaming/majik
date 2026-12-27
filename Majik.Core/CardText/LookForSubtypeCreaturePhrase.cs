using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>A private look followed by taking at most one creature and bottoming the rest
/// (CR 401.4, 608.2c, 701.20e). Reads the instruction independently of its ability frame.</summary>
internal static class LookForSubtypeCreaturePhrase
{
    private const string Start = "Look at the top ";
    private const string Middle = " cards of your library. You may put ";
    private const string End = " creature card from among them onto the battlefield. "
        + "Put the rest on the bottom of your library in a random order";

    private static readonly string[] Counts = ["two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    internal static EffectDef.LookForSubtypeCreatureToBattlefield? Read(string text)
    {
        if (!text.StartsWith(Start, StringComparison.Ordinal) || !text.EndsWith(End, StringComparison.Ordinal)) return null;
        var middle = text.IndexOf(Middle, Start.Length, StringComparison.Ordinal);
        if (middle < 0 || middle + Middle.Length >= text.Length - End.Length) return null;

        var count = Array.IndexOf(Counts, text[Start.Length..middle]);
        var kind = text[(middle + Middle.Length)..^End.Length];
        var space = kind.IndexOf(' ');
        if (count < 0 || space < 0) return null;

        var words = kind[(space + 1)..].Split(" or ", StringSplitOptions.None);
        var subtypes = new List<CardSubtype>(words.Length);
        foreach (var word in words)
        {
            if (!SubtypeNames.TryParse(word, out var subtype) || !SubtypeClasses.Creatures.Contains(subtype)
                || subtypes.Contains(subtype)) return null;
            subtypes.Add(subtype);
        }

        var effect = new EffectDef.LookForSubtypeCreatureToBattlefield(count + 2, new Seq<CardSubtype>(subtypes));
        return Print(effect) == text ? effect : null;
    }

    internal static string? Print(EffectDef.LookForSubtypeCreatureToBattlefield effect)
    {
        if (effect.Count < 2 || effect.Count - 2 >= Counts.Length) return null;
        return $"{Start}{Counts[effect.Count - 2]}{Middle}{Kind(effect.Subtypes)}{End}";
    }

    internal static string Kind(Seq<CardSubtype> subtypes)
    {
        var words = string.Join(" or ", subtypes.Select(SubtypeNames.Printed));
        return $"{LineText.Article(words)} {words}";
    }
}
