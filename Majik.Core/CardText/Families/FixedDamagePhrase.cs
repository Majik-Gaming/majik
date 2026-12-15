namespace Majik.Core.CardText;

/// <summary>The wording shared by fixed self-damage lines (CR 120.2). The callers decide the spell frame and target.</summary>
internal static class FixedDamagePhrase
{
    private const string Verb = " deals ";

    internal static (string Source, string Amount)? Read(string text, string target)
    {
        var end = $" damage to {target}.";
        if (!text.EndsWith(end, StringComparison.Ordinal)) return null;
        var verb = text.LastIndexOf(Verb, StringComparison.Ordinal);
        var start = verb + Verb.Length;
        var length = text.Length - end.Length - start;
        if (verb <= 0 || length <= 0 || !IsDigits(text.AsSpan(start, length))) return null;
        return (text[..verb], text.Substring(start, length));
    }

    internal static string Print(string source, string amount, string target) =>
        $"{source}{Verb}{amount} damage to {target}.";

    internal static bool IsDigits(ReadOnlySpan<char> text) =>
        !text.IsEmpty && !text.ContainsAnyExceptInRange('0', '9');
}
