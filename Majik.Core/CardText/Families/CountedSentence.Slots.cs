using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.CardText.Families;

internal static partial class CountedSentence
{
    internal const string WhereX = ", where X is ";

    internal enum Placement { DefinedX, AfterInstruction, BeforeDuration, BeforeGrant }

    internal static bool NeedsSource(QuantityDef amount) =>
        amount.AsCounted is { } counted && !LiveDefinition.NeedsNoSource(counted.Expression);

    internal static (string Head, QuantityDef Amount)? ReadWhereX(Phrase phrase, IGrammar grammar)
    {
        var at = phrase.Text.IndexOf(WhereX, StringComparison.Ordinal);
        if (at < 0) return null;
        return Amount(phrase, grammar, phrase.Text[(at + WhereX.Length)..]) is { } amount
            ? (phrase.Text[..at], amount) : null;
    }

    internal static (string Body, QuantityDef Amount, Placement Position)? ReadForEach(Phrase phrase, IGrammar grammar,
        string? duration = null, string? followingVerb = null)
    {
        var at = phrase.Text.IndexOf(ForEach, StringComparison.Ordinal);
        if (at < 0) return null;
        var from = at + ForEach.Length;
        var beforeDuration = duration is null ? -1 : phrase.Text.IndexOf(duration, from, StringComparison.Ordinal);
        var beforeVerb = followingVerb is null ? -1 : phrase.Text.IndexOf(followingVerb, from, StringComparison.Ordinal);
        var (end, position) = beforeVerb >= 0 && (beforeDuration < 0 || beforeVerb < beforeDuration)
            ? (beforeVerb, Placement.BeforeGrant)
            : beforeDuration >= 0 ? (beforeDuration, Placement.BeforeDuration) : (phrase.Text.Length, Placement.AfterInstruction);
        return Amount(phrase, grammar, "1" + ForEach + phrase.Text[from..end]) is QuantityDef.Scaled { Multiplier: 1 } amount
            ? (phrase.Text.Remove(at, end - at), amount, position) : null;
    }

    internal static string Insert(string body, QuantityDef amount, Placement position, IRenderer renderer,
        string? duration = null, string? followingVerb = null)
    {
        var printed = renderer.Render(NodeKind.Quantity, amount);
        if (position == Placement.DefinedX) return body + WhereX + printed;
        var at = position switch
        {
            Placement.BeforeDuration when duration is not null => body.LastIndexOf(duration, StringComparison.Ordinal),
            Placement.BeforeGrant when followingVerb is not null => body.IndexOf(followingVerb, StringComparison.Ordinal),
            Placement.AfterInstruction => body.Length,
            _ => -1,
        };
        return at >= 0 && printed.StartsWith("1" + ForEach, StringComparison.Ordinal)
            ? body.Insert(at, printed[1..])
            : throw new InvalidOperationException("The instruction has no place for this amount.");
    }
}
