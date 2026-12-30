using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The CR 702 keywords no whole-line family reads: neither as a bare line ("Name", "Name 1" or "Name {1}" on a
/// creature) nor on any line of the pool that begins with the keyword ("Crew 2" on a Vehicle, "Enchant creature",
/// "Protection from red"). A card that prints one has no definition form for it. The list only falls.
/// </summary>
[Trait("Category", "Guard")]
public sealed class UnreadKeywordListGuardTests(ITestOutputHelper output)
{
    private const string List = "Majik.Core.Api.Tests/Families/keywords-unread.tsv";

    private static IReadOnlyList<string> Listed(Ratchet.ITree tree) =>
        [.. Ratchet.Rows(tree.Read(List)).Select(row => row[0])];

    private static bool IsRead(string line)
    {
        var card = new CardEntity { Name = "Keyword Fixture", TypeLine = "Creature", OracleText = line };
        return FamilyRegistry.LineFamilies.Any(family => family.Read(card, line) is not null);
    }

    // The keywords a family reads on a printed line that begins with one. A line that begins with the card's own name
    // ("Storm's Wrath deals ...") prints no keyword.
    private static HashSet<string> ReadInThePool(IReadOnlyList<string> keywords)
    {
        var read = new HashSet<string>(StringComparer.Ordinal);
        if (keywords.Count == 0) return read;
        foreach (var card in AbilityCatalog.Pool())
        {
            foreach (var line in KeywordLinesOf(card))
            {
                if (line.StartsWith(card.Name, StringComparison.Ordinal)) continue;
                // "Echo of the First Murder — When ..." is a name for the ability, not the keyword (CR 207.2d). A keyword's
                // cost may stand before a dash too ("Prototype {1}{U}{U} — 2/1"): a name goes on with a word.
                var begins = keywords.Where(k => !read.Contains(k) && BeginsWith(line, k)).ToList();
                if (begins.Count > 0 && FamilyRegistry.LineFamilies.Any(family => family.Read(card, line) is not null))
                    read.UnionWith(begins);
            }
        }

        return read;
    }

    private static IEnumerable<string> KeywordLinesOf(CardEntity card) =>
        card.OracleText is { } text ? text.Split('\n')
        : PrintedLines.Of(card).Where(line => line is { Number: > 0, Face: null }).Select(line => line.Text);

    private static bool BeginsWith(string line, string keyword)
    {
        return line.StartsWith(keyword, StringComparison.Ordinal)
            && (line.Length == keyword.Length || !char.IsLetter(line[keyword.Length]))
            && (line.IndexOf(" — ", StringComparison.Ordinal) <= keyword.Length || !char.IsLetter(line[keyword.Length + 1]));
    }

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void EveryUnreadKeywordIsListed()
    {
        var bare = KeywordNames.All.Where(name => !IsRead(name) && !IsRead($"{name} 1") && !IsRead($"{name} {{1}}")).ToList();
        var filter = CardFilter.Current;
        var listed = Listed(Ratchet.Working);
        var keywords = KeywordNames.All.AsEnumerable();
        if (filter.IsActive)
        {
            var lines = filter.Names.Select(EmbeddedCardRepository.Shared.GetByName).OfType<CardEntity>()
                .SelectMany(card => KeywordLinesOf(card)
                    .Where(line => !line.StartsWith(card.Name, StringComparison.Ordinal))).ToArray();
            keywords = keywords.Where(name => lines.Any(line => BeginsWith(line, name))
                || listed.Contains(name) && !bare.Contains(name));
        }
        var relevant = keywords.ToHashSet(StringComparer.Ordinal);
        var candidates = bare.Where(relevant.Contains).ToList();
        var inThePool = ReadInThePool(candidates);
        var unread = candidates.Where(name => !inThePool.Contains(name))
            .Order(StringComparer.Ordinal).ToList();
        output.WriteLine(string.Join(Environment.NewLine, unread));

        // Unfiltered, every listed name counts: an entry that is no keyword fails too.
        (filter.IsActive ? listed.Where(relevant.Contains) : listed).Should().Equal(unread,
            "a new keyword gets a reader, or is listed; a keyword that gained one leaves " + List);
    }

    // A table new with this guard: a tree without it has nothing to compare with.
    [Fact]
    public void TheListOnlyFalls() => Ratchet.Rises(List, tree => Listed(tree.Read(List) is null ? Ratchet.Working : tree)
        .ToDictionary(name => name, _ => 1, StringComparer.Ordinal)).Should().BeEmpty();
}
