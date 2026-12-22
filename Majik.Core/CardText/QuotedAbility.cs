using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>
/// An ability a token is created with, printed in quotes inside the token instruction (CR 111.3). The quote is read by the
/// ability frames against a card that stands for the token, so "this token" is a whole reference to it (CR 201.5), and it is
/// read whole: it must print back exactly.
/// </summary>
internal static class QuotedAbility
{
    private const char Quote = '"';

    /// <summary>Cut a phrase that ends in one quote into the words before " with " or " and " and the quoted words.</summary>
    internal static bool TrySplit(string text, out string head, out string join, out string quoted)
    {
        head = join = quoted = "";
        var open = text.IndexOf(Quote, StringComparison.Ordinal);
        if (open <= 0 || text.Length < open + 2 || text[^1] != Quote) return false;
        quoted = text[(open + 1)..^1];
        if (quoted.Contains(Quote, StringComparison.Ordinal)) return false;
        var before = text[..open];
        join = before.EndsWith(" with ", StringComparison.Ordinal) ? "with"
            : before.EndsWith(" and ", StringComparison.Ordinal) ? "and" : "";
        if (join.Length == 0) return false;
        head = before[..^(join.Length + 2)];
        return true;
    }

    /// <summary>The ability the quoted words are, or null when they are not one ability read whole.</summary>
    internal static FrameDef? Read(string quoted, Seq<CardSubtype> subtypes)
    {
        var token = Token(subtypes);
        try
        {
            return Grammar.Engine.ReadAbilitySyntax<FrameDef>(quoted, token, out _) is { } frame
                && Print(frame, token) == quoted ? frame : null;
        }
        catch (Grammar.ConflictException)
        {
            return null;
        }
    }

    internal static string Render(FrameDef frame, Seq<CardSubtype> subtypes) => Print(frame, Token(subtypes));

    private static string Print(FrameDef frame, CardEntity token) =>
        Grammar.Engine.Start(token).Render(NodeKind.Ability, frame);

    // CR 111.4. A token is named for its subtypes; the reader needs only what it calls itself.
    private static CardEntity Token(Seq<CardSubtype> subtypes) =>
        new() { Name = "", TypeLine = $"Token Creature — {string.Join(' ', subtypes)}" };
}
