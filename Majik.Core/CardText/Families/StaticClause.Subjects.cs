using Majik.Core.CardData;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal static partial class StaticClause
{
    internal static (string Subject, string Parts)? Subject(string text, CardEntity? card, bool pronoun = false)
    {
        foreach (var verb in (ReadOnlySpan<string>)[" gets ", " has ", " is ", " can attack "])
        {
            var at = text.IndexOf(verb, StringComparison.Ordinal);
            if (at <= 0) continue;
            var words = text[..at];
            if (SelfReference.IsWholeReference(words, card) || pronoun && words == "it")
                return (words, text[(at + 1)..]);
        }
        return null;
    }

    // The actor is the source unless the clause explicitly asks about an attachment's bearer.
    internal static Selector Affects(Selector subject, ObjectFilter? condition, bool asksBearer = false) =>
        (subject, condition) switch
        {
            (_, null) => subject,
            (SourceSelector, { } guard) => Selector.SourceMatching(guard),
            (AttachedToSelector attached, { } guard) => Selector.AttachedToMatching(attached.Filter
                & (asksBearer ? guard : new ObjectFilter.SourceMatches(guard))),
            (ZoneSelector group, { } guard) => Selector.Permanents(new ObjectFilter.SourceMatches(guard) & group.Filter),
            _ => throw new ArgumentException("The clause has no static subject.", nameof(subject)),
        };
}
