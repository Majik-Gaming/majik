using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>
/// An ability a token is created with, printed in quotes inside the token instruction (CR 111.3). The quote is read by the
/// ability frames against a card that stands for the token, so "this token" is a whole reference to it (CR 201.5), and it is
/// read whole: it must print back exactly. A quote inside the quote is printed in single quotes, and a third level is not
/// read.
/// </summary>
internal static class QuotedAbility
{
    private const char Quote = '"';
    private const char Inner = '\'';

    /// <summary>What stands in a quote for the granting card's name (CR 201.5a) while the quote is read: a private-use
    /// character that no card text holds.</summary>
    internal const string GranterMark = "\uE000";

    /// <summary>A quote that names its granter is read only if the frame uses that reference, and a frame that uses it
    /// only from a quote that names it.</summary>
    internal static bool UsesGranterAsPrinted(string marked, TriggeredAbilityDef frame) =>
        marked.Contains(GranterMark, StringComparison.Ordinal) == frame.NamesGranter;

    /// <summary>Where the quote a phrase ends in opens: the first double quote, or the first single quote after "with" or "and",
    /// so an apostrophe in a word is no quote. Negative when the phrase ends in no quote.</summary>
    internal static int OpeningOf(string text)
    {
        if (text.Length == 0) return -1;
        if (text[^1] == Quote) return text.IndexOf(Quote, StringComparison.Ordinal);
        if (text[^1] != Inner) return -1;
        var with = text.IndexOf($" with {Inner}", StringComparison.Ordinal);
        var and = text.IndexOf($" and {Inner}", StringComparison.Ordinal);
        if (with >= 0 && (and < 0 || with < and)) return with + " with ".Length;
        return and < 0 ? -1 : and + " and ".Length;
    }

    /// <summary>Cut a phrase that ends in one quote into the words before " with " or " and " and the quoted words.</summary>
    internal static bool TrySplit(string text, out string head, out string join, out string quoted)
    {
        head = join = quoted = "";
        var open = OpeningOf(text);
        if (open <= 0 || text.Length < open + 2) return false;
        quoted = text[(open + 1)..^1];
        if (quoted.Contains(Quote, StringComparison.Ordinal) || text[^1] == Inner && OpeningOf(quoted) >= 0) return false;
        var before = text[..open];
        join = before.EndsWith(" with ", StringComparison.Ordinal) ? "with"
            : before.EndsWith(" and ", StringComparison.Ordinal) ? "and" : "";
        if (join.Length == 0) return false;
        head = before[..^(join.Length + 2)];
        return true;
    }

    /// <summary>The ability the quoted words are, or null when they are not one ability read whole.</summary>
    internal static FrameDef? Read(string quoted, Seq<CardSubtype> subtypes) => Read(quoted, Token(subtypes));

    /// <summary>The same, read against a card that stands for the permanent that has the ability, so "this creature" (or the
    /// permanent's other noun) is that permanent (CR 201.5).</summary>
    internal static FrameDef? Read(string quoted, CardEntity bearer)
    {
        try
        {
            return Grammar.Engine.ReadAbilitySyntax<FrameDef>(quoted, bearer, out _) is { } frame
                && Print(frame, bearer) == quoted ? frame : null;
        }
        catch (Grammar.ConflictException)
        {
            return null;
        }
    }

    internal static string Render(FrameDef frame, Seq<CardSubtype> subtypes) => Print(frame, Token(subtypes));

    // The ability is printed inside quotes, so a quote of its own is a single one.
    private static string Print(FrameDef frame, CardEntity token) =>
        Grammar.Engine.Start(token).Render(NodeKind.Ability, frame).Replace(Quote, Inner);

    // CR 111.4. A token is named for its subtypes; the reader needs only what it calls itself.
    private static CardEntity Token(Seq<CardSubtype> subtypes) =>
        new() { Name = "", TypeLine = $"Token Creature — {string.Join(' ', subtypes)}" };
}
