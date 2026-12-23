using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>Every playable card is played whole by <see cref="WholeCardInAGame"/> or is on the list of the cards that are
/// not, which only falls. It is a class of its own so that a change of a card record runs it and nothing slower.</summary>
[Trait("Category", "Guard")]
public sealed class WholeCardListGuardTests
{
    private const string NotPlayedList = "Majik.Core.Api.Tests/WholeCards/whole-card-not-played.tsv";

    private const string Tables = "scripts/generated-tables.tsv";

    private const string Switch = "MAJIK_UPDATE_WHOLE_CARD_LIST";

    private const string HowToClear = "A playable card must be played whole (\"Cards cannot be playable if some of their "
        + "abilities do not work\"). For a card named as not listed (it became playable, or a family now cites a line its own test proved): give each family it names a LineGame (a static "
        + "property `public static IPlaysLine LineGame` on the family's [PlaysFamily] test class, see docs/reference/proofs.md), "
        + "or leave the card refused. Never add a card to " + NotPlayedList + ". For a card the kit now plays or that is refused: "
        + "remove its row, with " + Switch + "=1 tools/test-slot.sh -- dotnet test Majik.Core.Api.Tests --filter "
        + "\"FullyQualifiedName~WholeCardListGuardTests.EveryPlayableCardIsPlayedWholeOrListed\"";

    /// <summary>A card that is newly playable is on no list, so it is played, or this fails and says what stops it.</summary>
    [Fact]
    public void EveryPlayableCardIsPlayedWholeOrListed()
    {
        var notPlayed = WholeCards.NotPlayed;
        if (Environment.GetEnvironmentVariable(Switch) == "1") Write(notPlayed.Keys);

        Problems(notPlayed, WholeCardGuardTests.Listed(Ratchet.Working, NotPlayedList)).Should().BeEmpty(HowToClear);
    }

    [Fact]
    public void TheListOfCardsNotPlayedOnlyFalls() =>
        Added(Ratchet.Working, Ratchet.Base).Should().BeEmpty("never add a card to this list: " + HowToClear);

    [Fact]
    public void ACardAddedByHandFails_AlsoInAListThatMoved_AndAListMainCannotGiveIsNoPass()
    {
        const string registry = "wholecardlist\t" + NotPlayedList + "\t1\n";
        var now = new Tree((NotPlayedList, "# text\nOld Card\nNew Card\n"), (Tables, registry));

        Added(now, new Tree((NotPlayedList, "Old Card\nGone Card\n"), (Tables, registry))).Should().Equal("New Card");
        Added(now, new Tree(("old/list.tsv", "Old Card\n"), (Tables, "wholecardlist\told/list.tsv\t1\n"))).Should().Equal("New Card");
        var unread = () => Added(now, new Tree((Tables, registry)));
        unread.Should().Throw<InvalidOperationException>().WithMessage("*" + NotPlayedList + "*");
        Added(now, new Tree((Tables, "wholecards\tother.tsv\t1\n"))).Should().BeEmpty("main has no such list: this is its first");
    }

    // The cards of the list that main's list does not have. No row of ratchet-growth.tsv allows one, unlike the other lists.
    // Main's list is where main's own table of generated files says, so a list that moved is still compared.
    private static IReadOnlyList<string> Added(Ratchet.ITree working, Ratchet.ITree? main)
    {
        if (main is null) return [];
        var registered = Ratchet.Rows(main.Read(Tables)).FirstOrDefault(row => row[0] == "wholecardlist")?[1];
        if (registered is null) return [];
        var before = main.Read(registered)
            ?? throw new InvalidOperationException($"{registered} of main cannot be read, so nothing shows that no card was added.");
        return [.. WholeCardGuardTests.Listed(working, NotPlayedList).Except(Ratchet.Rows(before).Select(row => row[0]), StringComparer.Ordinal)];
    }

    private sealed class Tree(params (string Path, string Text)[] files) : Ratchet.ITree
    {
        public string? Read(string path) => files.FirstOrDefault(file => file.Path == path).Text;

        public byte[] ReadBytes(string path) => throw new NotSupportedException();

        public IReadOnlyList<string> Files(string folder) => throw new NotSupportedException();
    }

    [Fact]
    public void ACardOfAListedFamilyMadePlayableFails()
    {
        var withoutAGame = FamilyRegistry.LineFamilies.Select(f => f.Name).Where(name => !WholeCards.LineGames.ContainsKey(name))
            .ToHashSet(StringComparer.Ordinal);
        var (card, family) = (from pair in WholeCards.NotPlayed
                              from line in WholeCards.LinesOf(pair.Key)
                              where line.Family is { } f && withoutAGame.Contains(f.Name)
                              select (pair.Key, line.Family!.Name)).First();

        // To the guard a card made playable is one that can be played and is on no list.
        var problems = Problems(WholeCards.NotPlayed, [.. WholeCards.NotPlayed.Keys.Where(name => name != card)]);

        problems.Should().ContainSingle().Which.Should().Contain(card).And.Contain("line ").And.Contain($"({family})")
            .And.Contain("no LineGame");
    }

    // What is wrong with the list, one line for each blocking line of a card not on it and for each row that is stale.
    private static IReadOnlyList<string> Problems(IReadOnlyDictionary<string, IReadOnlyList<string>> notPlayed,
        IReadOnlyList<string> listed)
    {
        var rows = listed.ToHashSet(StringComparer.Ordinal);
        return
        [
            .. notPlayed.Where(pair => !rows.Contains(pair.Key)).OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => "playable, not played whole and not listed: " + string.Join(" ", pair.Value)),
            .. listed.Where(card => !notPlayed.ContainsKey(card))
                .Select(card => $"{card}: the kit plays it now, or it is refused: its row leaves the list."),
            .. listed.SequenceEqual(listed.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
                ? Array.Empty<string>() : ["the list is sorted and names each card once."],
        ];
    }

    // The generator only takes rows away: a card is written only when this tree or main already lists it. A tree of main
    // without the list makes the first one.
    private static void Write(IEnumerable<string> notPlayed)
    {
        var onMain = Ratchet.Base?.Read(NotPlayedList);
        if (onMain is not null)
        {
            var known = Ratchet.Rows(onMain).Concat(Ratchet.Rows(Ratchet.Working.Read(NotPlayedList)))
                .Select(row => row[0]).ToHashSet(StringComparer.Ordinal);
            notPlayed = notPlayed.Where(known.Contains);
        }

        File.WriteAllText(Path.Combine(Ratchet.RepoRoot(), NotPlayedList),
            "# Playable cards the whole-card kit does not play whole. Only falls: never add a card. Written by "
            + "WholeCardListGuardTests with " + Switch + "=1.\n"
            + string.Concat(notPlayed.Order(StringComparer.Ordinal).Select(card => card + "\n")));
    }
}
