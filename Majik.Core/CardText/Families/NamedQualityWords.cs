using Majik.Core.CardData;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>A name after its noun and before any qualifying zone or clause (CR 201.2, 201.2a).</summary>
internal static class NamedQualityWords
{
    internal const string Named = " named ";
    private const string Or = " or ";

    // The caller supplies the bounded span. Commas, apostrophes and "or" can belong to a name, but a second
    // named clause needs its own reader unless the whole span is itself a printed card name.
    internal static ObjectFilter.HasName? ReadName(ReadOnlySpan<char> name) =>
        !name.IsEmpty && char.IsLetterOrDigit(name[0]) && name.SequenceEqual(name.Trim())
        && !name.ContainsAny('\r', '\n', '"')
        && (!name.Contains(Named, StringComparison.Ordinal) || KnownName(name)) ? new(name.ToString()) : null;

    internal static (string Noun, ObjectFilter.HasName Name)? Split(string text)
    {
        var mark = text.IndexOf(Named, StringComparison.Ordinal);
        return mark > 0 && ReadName(text.AsSpan(mark + Named.Length)) is { } name ? (text[..mark], name) : null;
    }

    internal static string Qualifier(ObjectFilter.HasName filter) => "named " + filter.Name;

    internal static ObjectFilter? ReadCard(ReadOnlySpan<char> words, bool plural, bool alternatives = false)
    {
        var head = plural ? "cards named " : "card named ";
        if (!words.StartsWith(head, StringComparison.Ordinal)) return null;
        var name = words[head.Length..];
        // A single printed name wins over parsing its "or" as an instruction. For an alternative each side must
        // itself be the name of a card, so an unrelated clause cannot become a second name (CR 701.23a).
        var split = alternatives ? name.IndexOf(Or, StringComparison.Ordinal) : -1;
        if (split > 0 && !KnownName(name))
        {
            while (split > 0)
            {
                if (KnownName(name[..split]) && KnownName(name[(split + Or.Length)..]))
                    return ReadName(name[..split])! | ReadName(name[(split + Or.Length)..])!;
                var next = name[(split + Or.Length)..].IndexOf(Or, StringComparison.Ordinal);
                if (next < 0) break;
                split += Or.Length + next;
            }
        }
        return name.Contains(" card", StringComparison.Ordinal) ? null : ReadName(name);
    }

    private static bool KnownName(ReadOnlySpan<char> name) =>
        EmbeddedCardRepository.Shared.GetByName(name.ToString()) is { } card && name.SequenceEqual(card.Name);

    internal static string? PrintCard(ObjectFilter filter, bool plural, bool alternatives = false) => filter switch
    {
        ObjectFilter.HasName name => (plural ? "cards" : "card") + Named + name.Name,
        ObjectFilter.Or(ObjectFilter.HasName first, ObjectFilter.HasName second) when alternatives =>
            (plural ? "cards" : "card") + Named + first.Name + Or + second.Name,
        _ => null,
    };
}
