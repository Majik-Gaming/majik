using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.CardText.Families;

internal static partial class CountedSentence
{
    internal const string WhereX = ", where X is ";

    private const string Recipient = " to ";

    internal enum Placement { DefinedX, AfterInstruction, BeforeDuration, BeforeGrant, EqualToAfterInstruction, EqualToBeforeRecipient }

    internal static bool NeedsSource(QuantityDef amount) =>
        amount.AsCounted is { } counted && !LiveDefinition.NeedsNoSource(counted.Expression);

    internal static (string Head, QuantityDef Amount)? ReadWhereX(Phrase phrase, IGrammar grammar,
        bool readsObjectAmount = false, bool bindsObjectAmount = false)
    {
        var at = IndexOutsideQuotes(phrase.Text, WhereX);
        if (at < 0) return null;
        var noun = phrase.Text[(at + WhereX.Length)..];
        var objectAmount = bindsObjectAmount ? ObjectAmountWords.ReadBound(phrase with { Text = noun })
            : readsObjectAmount ? ObjectAmountWords.Read(noun, phrase.Card) : null;
        return (objectAmount ?? Amount(phrase, grammar, noun)) is { } amount
            ? (phrase.Text[..at], amount) : null;
    }

    internal static (string Body, QuantityDef Amount, Placement Position)? ReadForEach(Phrase phrase, IGrammar grammar,
        string? duration = null, string? followingVerb = null, int multiplier = 1)
    {
        var at = IndexOutsideQuotes(phrase.Text, ForEach);
        if (at < 0) return null;
        var from = at + ForEach.Length;
        var beforeDuration = duration is null ? -1 : phrase.Text.IndexOf(duration, from, StringComparison.Ordinal);
        var beforeVerb = followingVerb is null ? -1 : phrase.Text.IndexOf(followingVerb, from, StringComparison.Ordinal);
        var (end, position) = beforeVerb >= 0 && (beforeDuration < 0 || beforeVerb < beforeDuration)
            ? (beforeVerb, Placement.BeforeGrant)
            : beforeDuration >= 0 ? (beforeDuration, Placement.BeforeDuration) : (phrase.Text.Length, Placement.AfterInstruction);
        return Amount(phrase, grammar, DefinitionLiterals.Number(multiplier) + ForEach + phrase.Text[from..end])
            is QuantityDef.Scaled amount && amount.Multiplier == multiplier
            ? (phrase.Text.Remove(at, end - at), amount, position) : null;
    }

    // When the amount follows the unit itself, the recipient follows the count. The noun cannot also say " to ".
    internal static (string Body, QuantityDef Amount, Placement Position)? ReadEqualTo(Phrase phrase, IGrammar grammar,
        string? unit, bool readsObjectAmount = false, bool bindsObjectAmount = false)
    {
        var text = phrase.Text;
        var at = IndexOutsideQuotes(text, EqualTo);
        if (at < 0) return null;
        var start = at + EqualTo.Length;
        var beforeRecipient = unit is not null && text.AsSpan(0, at).EndsWith(unit, StringComparison.Ordinal);
        var end = beforeRecipient ? text.IndexOf(Recipient, start, StringComparison.Ordinal) : text.Length;
        if (end <= start) return null;
        var noun = text[start..end];
        var value = bindsObjectAmount ? ObjectAmountWords.ReadBound(phrase with { Text = noun })
            : readsObjectAmount ? ObjectAmountWords.Read(noun, phrase.Card) : null;
        // An object amount binds its whole wording. Of the other amounts, only devotion includes " to ".
        return (value ?? Amount(phrase, grammar, noun)) is not { } amount
            || value is null && noun.Contains(Recipient, StringComparison.Ordinal) && amount is not QuantityDef.DevotionCount ? null
            : (text.Remove(at, end - at), amount, beforeRecipient ? Placement.EqualToBeforeRecipient : Placement.EqualToAfterInstruction);
    }

    internal static int IndexOutsideQuotes(string text, string marker)
    {
        var start = 0;
        while (true)
        {
            var found = text.IndexOf(marker, start, StringComparison.Ordinal);
            if (found < 0) return -1;
            var quote = text.IndexOf('"', start);
            if (quote < 0 || found < quote) return found;
            var close = text.IndexOf('"', quote + 1);
            if (close < 0) return -1;
            start = close + 1;
        }
    }

    internal static string Insert(string body, QuantityDef amount, Placement position, IRenderer renderer,
        string? duration = null, string? followingVerb = null)
    {
        var printed = ObjectAmountWords.Print(amount) ?? renderer.Render(NodeKind.Quantity, amount);
        if (position == Placement.DefinedX) return body + WhereX + printed;
        if (position == Placement.EqualToAfterInstruction) return body + EqualTo + printed;
        if (position == Placement.EqualToBeforeRecipient && followingVerb is not null
            && body.LastIndexOf(followingVerb, StringComparison.Ordinal) is >= 0 and var recipient)
            return body.Insert(recipient, EqualTo + printed);
        var at = position switch
        {
            Placement.BeforeDuration when duration is not null => body.LastIndexOf(duration, StringComparison.Ordinal),
            Placement.BeforeGrant when followingVerb is not null => body.IndexOf(followingVerb, StringComparison.Ordinal),
            Placement.AfterInstruction => body.Length,
            _ => -1,
        };
        var multiplier = printed.IndexOf(ForEach, StringComparison.Ordinal);
        return at >= 0 && amount is QuantityDef.Scaled && multiplier > 0
            ? body.Insert(at, printed[multiplier..])
            : throw new InvalidOperationException("The instruction has no place for this amount.");
    }
}
