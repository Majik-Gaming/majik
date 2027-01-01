using System.Collections.Frozen;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Targeting;
using Majik.Core.Tokens;

namespace Majik.Core.CardText.Families;

/// <summary>A name after its noun and before any qualifying zone or clause (CR 201.2, 201.2a).</summary>
internal static partial class NamedQualityWords
{
    internal const string NameMarker = " named ";
    private const string Or = " or ";

    private static readonly Lazy<FrozenSet<string>> Names = new(IndexNames);

    // CR 111.4. Read stated names from creation text, including the legendary appositive and
    // copy exceptions. The name ends before the instructions or abilities of the token.
    private const string NameEnd = @"(?=\.|, (?:then|where) | (?:with|that's|that is|attached|at the|for each|equal to) |$)";
    [GeneratedRegex(@"\b[Cc]reates? (?:(?<name>[^.:\r\n]+?), a legendary [^.:\r\n]+? tokens?\b|"
        + @"[^.:\r\n]+? tokens? (?:with [a-z, ]+ )?named (?<name>[^.:\r\n]+?)" + NameEnd
        + @"|a token that's a copy of [^.:\r\n]+?, except it's a [^.:\r\n]+? named (?<name>[^.:\r\n]+?)" + NameEnd + ")",
        RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex TokenCreation();

    private static FrozenSet<string> IndexNames()
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var predefined = PredefinedToken.All.Where(token => token.StatedName is not null)
            .ToDictionary(token => token.Name + " token", token => token.StatedName!, StringComparer.Ordinal);
        foreach (var card in EmbeddedCardRepository.SharedRows)
        {
            if (card.Faces.Count == 0)
            {
                names.UnionWith(card.Name.Split(" // ", StringSplitOptions.None));
                AddTokenNames(card.OracleText);
            }
            else
            {
                foreach (var face in card.Faces)
                {
                    names.Add(face.Name);
                    AddTokenNames(face.OracleText);
                }
            }
        }
        return names.ToFrozenSet(StringComparer.Ordinal);

        void AddTokenNames(string? oracle)
        {
            if (oracle is null || !oracle.Contains("token", StringComparison.Ordinal)) return;
            foreach (Match creation in TokenCreation().Matches(oracle))
                names.Add(creation.Groups["name"].Value);
            // CR 111.10: the name can come from the predefined kind named by the maker.
            foreach (var (kind, statedName) in predefined)
                if (oracle.Contains(kind, StringComparison.Ordinal)) names.Add(statedName);
        }
    }

    // A detached reading only needs the source when its printed name is absent from the index.
    internal static string? SourceFor(string words, CardEntity? card)
    {
        if (card is null || !words.Contains(NameMarker, StringComparison.Ordinal)) return null;
        if (NeedsSource(card.Name)) return card.Name;
        foreach (var face in card.Faces)
            if (NeedsSource(face.Name)) return face.Name;
        return null;

        bool NeedsSource(string name) => name.Length > 0 && words.Contains(name, StringComparison.Ordinal) && ReadName(name) is null;
    }

    // The caller bounds the span by removing the syntax of the noun, zone and controller.
    internal static ObjectFilter.HasName? ReadName(ReadOnlySpan<char> name, CardEntity? card = null) =>
        !name.IsEmpty && KnownName(name, card) ? new(name.ToString()) : null;

    internal static (string Noun, ObjectFilter.HasName Name)? Split(string text, CardEntity? card = null)
    {
        var mark = text.IndexOf(NameMarker, StringComparison.Ordinal);
        return mark > 0 && ReadName(text.AsSpan(mark + NameMarker.Length), card) is { } name ? (text[..mark], name) : null;
    }

    internal static string Qualifier(ObjectFilter.HasName filter) => "named " + filter.Name;

    internal static ObjectFilter? ReadCard(ReadOnlySpan<char> words, bool plural, bool alternatives = false, CardEntity? card = null)
    {
        var head = plural ? "cards named " : "card named ";
        if (!words.StartsWith(head, StringComparison.Ordinal)) return null;
        var name = words[head.Length..];
        // A single printed name wins over parsing its "or" as an instruction (CR 701.23a).
        if (ReadName(name, card) is { } whole) return whole;
        if (!alternatives) return null;
        for (var split = name.IndexOf(Or, StringComparison.Ordinal); split > 0;)
        {
            if (ReadName(name[..split], card) is { } first
                && ReadName(name[(split + Or.Length)..], card) is { } second) return first | second;
            var next = name[(split + Or.Length)..].IndexOf(Or, StringComparison.Ordinal);
            if (next < 0) break;
            split += Or.Length + next;
        }
        return null;
    }

    private static bool KnownName(ReadOnlySpan<char> name, CardEntity? card)
    {
        if (name.Contains(" // ", StringComparison.Ordinal)) return false;
        if (card is not null)
        {
            if (name.SequenceEqual(card.Name)) return true;
            foreach (var face in card.Faces)
                if (name.SequenceEqual(face.Name)) return true;
        }
        return Names.Value.GetAlternateLookup<ReadOnlySpan<char>>().Contains(name);
    }

    internal static string? PrintCard(ObjectFilter filter, bool plural, bool alternatives = false) => filter switch
    {
        ObjectFilter.HasName name => (plural ? "cards" : "card") + NameMarker + name.Name,
        ObjectFilter.Or(ObjectFilter.HasName first, ObjectFilter.HasName second) when alternatives =>
            (plural ? "cards" : "card") + NameMarker + first.Name + Or + second.Name,
        _ => null,
    };
}
