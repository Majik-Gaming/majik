using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The delayed instruction after the creation or entry sentence (CR 603.7, 511.2, 513.2).</summary>
internal static class TokenFateWords
{
    private const string Exile = ". Exile ";
    private const string Sacrifice = ". Sacrifice ";

    internal static bool MayHaveFate(string text) =>
        text.Contains(Exile, StringComparison.Ordinal) || text.Contains(Sacrifice, StringComparison.Ordinal);

    internal static TokenFate? Read(ref string text)
    {
        var split = Split(text, out var how, out var when, out var subject);
        if (split < 0) return null;
        TokenFateReference? reference = subject switch
        {
            "it" => TokenFateReference.It,
            "that token" => TokenFateReference.ThatToken,
            "the token" => TokenFateReference.TheToken,
            "them" => TokenFateReference.Them,
            "those tokens" => TokenFateReference.ThoseTokens,
            "the tokens" => TokenFateReference.TheTokens,
            _ => null,
        };
        if (reference is not { } words) return null;
        text = text[..split];
        return new(how, when, words);
    }

    internal static int Split(ReadOnlySpan<char> text, out TokenFateAction how, out TokenFateTiming when, out ReadOnlySpan<char> subject)
    {
        how = default;
        when = default;
        subject = default;
        string timing;
        if (text.EndsWith(TokenFate.EndOfCombat, StringComparison.Ordinal))
            (when, timing) = (TokenFateTiming.EndOfCombat, TokenFate.EndOfCombat);
        else if (text.EndsWith(TokenFate.NextEndStep, StringComparison.Ordinal))
            (when, timing) = (TokenFateTiming.NextEndStep, TokenFate.NextEndStep);
        else if (text.EndsWith(TokenFate.YourNextEndStep, StringComparison.Ordinal))
            (when, timing) = (TokenFateTiming.YourNextEndStep, TokenFate.YourNextEndStep);
        else return -1;

        var sacrifice = text.LastIndexOf(Sacrifice, StringComparison.Ordinal);
        var exile = text.LastIndexOf(Exile, StringComparison.Ordinal);
        var split = Math.Max(exile, sacrifice);
        if (split < 0) return -1;
        var verb = exile > sacrifice ? Exile : Sacrifice;
        how = exile > sacrifice ? TokenFateAction.Exile : TokenFateAction.Sacrifice;
        if (split + verb.Length > text.Length - timing.Length) return -1;
        subject = text[(split + verb.Length)..^timing.Length];
        return split;
    }
}
