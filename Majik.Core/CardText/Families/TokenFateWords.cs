using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The delayed instruction after the creation or entry sentence (CR 603.7, 511.2, 513.2).</summary>
internal static class TokenFateWords
{
    private const string ReturnHand = " to its owner's hand";
    private const string ReturnHands = " to their owners' hands";
    private const string LibraryTop = " on top of its owner's library";

    internal static bool TryReadInstruction(ReadOnlySpan<char> text, out TokenFateAction action,
        out TokenFateTiming timing, out bool timingFirst, out ReadOnlySpan<char> subject, out bool plural)
    {
        action = default;
        plural = false;
        subject = default;
        if (!TrySplitTiming(text, out timing, out timingFirst, out var instruction)) return false;
        var space = instruction.IndexOf(' ');
        if (space <= 0 || space == instruction.Length - 1) return false;
        var who = instruction[(space + 1)..];
        switch (instruction[..space])
        {
            case "exile" or "Exile": action = TokenFateAction.Exile; break;
            case "sacrifice" or "Sacrifice": action = TokenFateAction.Sacrifice; break;
            case "destroy" or "Destroy": action = TokenFateAction.Destroy; break;
            case "return" or "Return" when who.EndsWith(ReturnHand, StringComparison.Ordinal):
                action = TokenFateAction.ReturnToHand; who = who[..^ReturnHand.Length]; break;
            case "return" or "Return" when who.EndsWith(ReturnHands, StringComparison.Ordinal):
                action = TokenFateAction.ReturnToHand; who = who[..^ReturnHands.Length]; plural = true; break;
            case "put" or "Put" when who.EndsWith(LibraryTop, StringComparison.Ordinal):
                action = TokenFateAction.PutOnTop; who = who[..^LibraryTop.Length]; break;
            default: return false;
        }
        subject = who;
        return !subject.IsEmpty;
    }

    private static readonly TokenFateTiming[] Timings =
        [TokenFateTiming.EndOfCombat, TokenFateTiming.NextEndStep, TokenFateTiming.YourNextEndStep];

    private static bool TrySplitTiming(ReadOnlySpan<char> text, out TokenFateTiming timing,
        out bool timingFirst, out ReadOnlySpan<char> instruction)
    {
        foreach (var step in Timings)
        {
            var words = TokenFate.TimingWords(step).AsSpan();
            if (text.EndsWith(words, StringComparison.Ordinal))
            {
                (timing, timingFirst) = (step, false);
                instruction = text[..^words.Length];
                return true;
            }
            if (text.StartsWith(words[1..], StringComparison.OrdinalIgnoreCase) && text.Length > words.Length
                && text[(words.Length - 1)..].StartsWith(", ", StringComparison.Ordinal))
            {
                (timing, timingFirst) = (step, true);
                instruction = text[(words.Length + 1)..];
                return true;
            }
        }
        timing = default;
        timingFirst = false;
        instruction = default;
        return false;
    }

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
        var split = Math.Max(text.LastIndexOf(Sacrifice, StringComparison.Ordinal), text.LastIndexOf(Exile, StringComparison.Ordinal));
        if (split < 0 || !TryReadInstruction(text[(split + 2)..], out how, out when, out var first, out subject, out _)) return -1;
        if (first) return -1;
        return split;
    }
}
