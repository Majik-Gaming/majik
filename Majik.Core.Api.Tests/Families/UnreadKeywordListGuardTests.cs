using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The CR 702 keywords no whole-line family reads as a line of their own ("Name", "Name 1" or "Name {1}" on a
/// creature): a card that prints one has no definition form for it. The list only falls.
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

    [Fact]
    public void EveryUnreadKeywordIsListed()
    {
        var unread = KeywordNames.All.Where(name => !IsRead(name) && !IsRead($"{name} 1") && !IsRead($"{name} {{1}}"))
            .Order(StringComparer.Ordinal).ToList();
        output.WriteLine(string.Join(Environment.NewLine, unread));

        Listed(Ratchet.Working).Should().Equal(unread,
            "a new keyword gets a reader, or is listed; a keyword that gained one leaves " + List);
    }

    // A table new with this guard: a tree without it has nothing to compare with.
    [Fact]
    public void TheListOnlyFalls() => Ratchet.Rises(List, tree => Listed(tree.Read(List) is null ? Ratchet.Working : tree)
        .ToDictionary(name => name, _ => 1, StringComparer.Ordinal)).Should().BeEmpty();
}
