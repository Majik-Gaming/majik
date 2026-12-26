using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>The controller words of a noun (CR 102.2–4, 109.5).</summary>
internal static class ControllerPhrase
{
    internal const string Yours = "you control";
    internal const string Different = "you don't control";
    internal const string Opposing = "an opponent controls";
    internal const string OpposingPlural = "your opponents control";

    private static readonly (string Words, ObjectFilter Filter)[] GroupRiders =
    [
        (Yours, ObjectFilter.YouControl),
        (Different, ObjectFilter.OpponentControls),
        (OpposingPlural, ObjectFilter.AnOpponentControls),
    ];

    internal static ObjectFilter? ReadGroupRider(ref string tail, bool anyController = true)
    {
        foreach (var (words, filter) in GroupRiders)
        {
            if (!anyController && filter != ObjectFilter.YouControl) break;
            if (!tail.StartsWith(words, StringComparison.Ordinal)
                || tail.Length > words.Length && tail[words.Length] != ' ') continue;
            tail = tail.Length == words.Length ? "" : tail[(words.Length + 1)..];
            return filter;
        }
        return null;
    }
}
