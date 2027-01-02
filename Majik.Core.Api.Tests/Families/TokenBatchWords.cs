using System.Text.RegularExpressions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Splits the printed batch for the game witnesses independently of the definition reader.</summary>
internal sealed partial record TokenBatchWords(string Body, CountedWords? Count, int Each, bool ColorsPaid)
{
    private const string Where = ", where x is ";
    private const string Equal = " equal to ";
    private const string ForEach = " for each ";

    [GeneratedRegex("""(?<body>(?:"[^"]*"|[^"])*?)(?<after>, where X is | equal to | for each )(?<count>.+)$""",
        RegexOptions.IgnoreCase)]
    private static partial Regex Suffix();

    internal static TokenBatchWords? Read(string words)
    {
        var labeled = words.IndexOf(" — ", StringComparison.Ordinal);
        if (labeled >= 0) words = words[(labeled + 3)..];
        if (words.StartsWith("for each ", StringComparison.OrdinalIgnoreCase))
        {
            var comma = words.IndexOf(", ", StringComparison.Ordinal);
            if (comma < 0) return null;
            return ReadCreation(words[(comma + 2)..], words["for each ".Length..comma], ForEach);
        }
        var suffix = Suffix().Match(words);
        return suffix.Success
            ? ReadCreation(suffix.Groups["body"].Value, suffix.Groups["count"].Value,
                suffix.Groups["after"].Value.ToLowerInvariant())
            : ReadCreation(words, null, null);
    }

    private static TokenBatchWords? ReadCreation(string creation, string? amount, string? join)
    {
        if (creation.StartsWith("you ", StringComparison.OrdinalIgnoreCase)) creation = creation[4..];
        if (!creation.StartsWith("create ", StringComparison.OrdinalIgnoreCase)) return null;
        var pieces = creation[7..].Split(' ', 2);
        if (pieces is not [var quantity, var body]) return null;
        var each = quantity switch { "a" or "an" or "X" => 1, "two" => 2, "three" => 3, _ => 0 };
        if (join == Equal)
        {
            if (!creation.StartsWith("create a number of ", StringComparison.OrdinalIgnoreCase)) return null;
            body = creation[19..];
        }
        else if (join == Where && quantity != "X" || join is null && quantity != "X" || each == 0)
            return null;

        var colors = amount == "color of mana spent to cast this spell";
        var counted = amount is null || colors ? null : CountedWords.ForTokens(amount);
        if (amount is not null && counted is null && !colors) return null;
        if (join == ForEach && each == 1 && body.EndsWith(" token", StringComparison.Ordinal))
            body += "s";
        if (join == ForEach && each == 1)
            body = body.Replace(" creature token with ", " creature tokens with ", StringComparison.Ordinal);
        return new(body, counted, each, colors);
    }
}
