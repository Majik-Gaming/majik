namespace Majik.Core.CardText;

/// <summary>The wording shared by fixed self-damage lines (CR 120.2). The callers decide the spell frame and target.</summary>
internal static class FixedDamagePhrase
{
    private const string Verb = " deals ";

    /// <summary>The amount word of a spell whose X its caster announces (CR 601.2b).</summary>
    internal const string AnnouncedX = "X";

    /// <param name="text">The line.</param>
    /// <param name="target">The recipient phrase the line ends with.</param>
    /// <param name="announcedX">Also read the amount <see cref="AnnouncedX"/>.</param>
    internal static (string Source, string Amount)? Read(string text, string target, bool announcedX = false)
    {
        var end = $" damage to {target}.";
        if (!text.EndsWith(end, StringComparison.Ordinal)) return null;
        var verb = text.LastIndexOf(Verb, StringComparison.Ordinal);
        var start = verb + Verb.Length;
        var length = text.Length - end.Length - start;
        if (verb <= 0 || length <= 0) return null;
        var amount = text.AsSpan(start, length);
        if (!IsDigits(amount) && !(announcedX && amount is AnnouncedX)) return null;
        return (text[..verb], text.Substring(start, length));
    }

    internal static string Print(string source, string amount, string target) =>
        $"{source}{Verb}{amount} damage to {target}.";

    internal static bool IsDigits(ReadOnlySpan<char> text) =>
        !text.IsEmpty && !text.ContainsAnyExceptInRange('0', '9');
}
