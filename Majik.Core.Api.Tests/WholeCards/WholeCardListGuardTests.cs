using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>Every playable card is played whole by <see cref="WholeCardInAGame"/> or is on the list of the cards that are
/// not, which only falls. The list is an allowance: a row whose card the kit now plays is printed and waits for the
/// scheduled cleanup (<c>tools/lower-ratchets.sh</c>), so that two card pull requests do not delete neighbouring lines.
/// Such a row allows nothing: a listed card must also be one that main's data shows main did not play whole.</summary>
[Trait("Category", "Guard")]
public sealed class WholeCardListGuardTests(ITestOutputHelper output)
{
    private const string NotPlayedList = "Majik.Core.Api.Tests/WholeCards/whole-card-not-played.tsv";

    private const string Tables = "scripts/generated-tables.tsv";

    private const string NoLineGame = "Majik.Core.Api.Tests/WholeCards/whole-card-no-line-game.tsv";

    private const string DeclinedList = "Majik.Core.Api.Tests/WholeCards/whole-card-declined.tsv";

    private const string Records = "Majik.Core/CardData/Records";

    private const string Switch = "MAJIK_UPDATE_WHOLE_CARD_LIST";

    private const string HowToClear = "A playable card must be played whole (\"Cards cannot be playable if some of their "
        + "abilities do not work\"). For a card named as not listed (it became playable, or a family now cites a line its own test proved): give each family it names a LineGame (a static "
        + "property `public static IPlaysLine LineGame` on the family's [PlaysFamily] test class, see docs/reference/proofs.md), "
        + "or leave the card refused. Never add a card to " + NotPlayedList + ". A card the kit now plays needs nothing: the "
        + "scheduled cleanup removes its row. For a card that is refused or left the pool: remove its row, with " + Switch + "=1 tools/test-slot.sh -- dotnet test Majik.Core.Api.Tests --filter "
        + "\"FullyQualifiedName~WholeCardListGuardTests.EveryPlayableCardIsPlayedWholeOrListed\"";

    /// <summary>A card that is newly playable is on no list, so it is played, or this fails and says what stops it.</summary>
    [Fact]
    [Trait("ReleaseCohort", "MAJIK_UPDATE_WHOLE_CARD_LIST")]
    public void EveryPlayableCardIsPlayedWholeOrListed()
    {
        var notPlayed = WholeCards.NotPlayed;
        if (Environment.GetEnvironmentVariable(Switch) == "1") Write(notPlayed.Keys);

        var listed = WholeCardGuardTests.Listed(Ratchet.Working, NotPlayedList);
        var playedOnMain = PlayedOnMain(Ratchet.Base, listed.Where(notPlayed.ContainsKey));
        Problems(notPlayed, listed, WholeCards.PlayableCards, playedOnMain, output.WriteLine).Should().BeEmpty(HowToClear);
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
        var registered = Registered(main)?[1];
        if (registered is null) return [];
        var before = main.Read(registered)
            ?? throw new InvalidOperationException($"{registered} of main cannot be read, so nothing shows that no card was added.");
        return [.. WholeCardGuardTests.Listed(working, NotPlayedList).Except(Ratchet.Rows(before).Select(row => row[0]), StringComparer.Ordinal)];
    }

    // The row of the not-played list in a tree's table of generated files; null when the tree has no such list yet. The
    // table itself has always been there: one that cannot be read is no pass.
    private static string[]? Registered(Ratchet.ITree tree) =>
        Ratchet.Rows(tree.Read(Tables)
                ?? throw new InvalidOperationException($"{Tables} of main cannot be read, so nothing shows what main played."))
            .FirstOrDefault(row => row[0] == "wholecardlist");

    // The cards among these that main played whole, as far as its own data shows. A card stops being one when main's record
    // cites a family that main lists as without a LineGame, or main lists it as declined by a family's game. Both lists are
    // exact on main, so a row of the not-played list that waits for the cleanup is found here when the card it names is no
    // longer played. Where main's table of generated files still judges the list exact, every row of it is current.
    private static IReadOnlySet<string> PlayedOnMain(Ratchet.ITree? main, IEnumerable<string> cards)
    {
        var asked = cards.ToHashSet(StringComparer.Ordinal);
        if (main is null || Registered(main)?[3] != "ratchet") return new HashSet<string>();
        var noGame = WholeCardGuardTests.Listed(main, NoLineGame).ToHashSet(StringComparer.Ordinal);
        asked.ExceptWith(Ratchet.Rows(main.Read(DeclinedList)).Select(row => row[1]));
        foreach (var record in main.Sources([Records], ".tsv").Select(file => CardRecords.Parse(file.Text)))
        {
            // As the kit reads a record (WholeCards.LinesOf): each printed line by its first family.
            if (record.Lines.Where(line => line.Line > 0)
                .Select(line => line.ProvedBy.FirstOrDefault(p => p.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal)))
                .Any(proof => proof is not null && HasNoGame(proof, noGame))) asked.Remove(record.Card);
        }

        return asked;
    }

    // Whether the proof cites a family without a game. Where several families cite under one name, only when none has one.
    private static bool HasNoGame(string proof, IReadOnlySet<string> noGame)
    {
        var name = proof[CardRecords.FamilyProofPrefix.Length..proof.IndexOf('(', StringComparison.Ordinal)];
        var citing = FamilyRegistry.LineFamilies.Where(f => f.CitationNames.Contains(name)).Select(f => f.Name).ToList();
        return citing.Count == 0 ? noGame.Contains(name) : citing.All(noGame.Contains);
    }

    [Fact]
    public void ARowOfACardTheKitNowPlaysIsPrintedAndIsNoProblem()
    {
        var card = WholeCards.Cards[0];
        var printed = new List<string>();

        var problems = Problems(WholeCards.NotPlayed, Sorted([.. WholeCards.NotPlayed.Keys, card]), WholeCards.PlayableCards,
            new HashSet<string>(), printed.Add);

        problems.Should().BeEmpty("two changes that complete a card together pass in either order, and neither deletes a row");
        printed.Should().ContainSingle().Which.Should().StartWith(card + ":");
    }

    /// <summary>One change gives the game of one of a card's families, another the other's: neither touches the list, and
    /// the second is checked against a main that has the first (CR 113.1: every ability of the card).</summary>
    [Fact]
    public void TwoChangesThatCompleteACardTogetherPassInEitherOrder()
    {
        var card = WholeCards.Cards.First(name => WholeCards.LinesOf(name).Where(l => l.Family is not null)
            .Select(l => l.Family!.Name).Distinct().Count() == 2);
        var lines = WholeCards.LinesOf(card).Where(l => l.Family is not null).DistinctBy(l => l.Family!.Name).ToList();
        var listed = Sorted([.. WholeCards.NotPlayed.Keys.Append(card)]);

        foreach (var (first, second) in new[] { (lines[0], lines[1]), (lines[1], lines[0]) })
        {
            var games = WholeCards.LineGames.Where(game => game.Key != second.Family!.Name)
                .ToDictionary(game => game.Key, game => game.Value);
            var onlyFirst = new Dictionary<string, IReadOnlyList<string>>(WholeCards.NotPlayed, StringComparer.Ordinal)
            {
                [card] = [.. WholeCards.Blockers(card, WholeCards.LinesOf(card), games)],
            };
            // Main had neither game when the first change merged, and lacks the second's when the second is checked.
            var main = MainWith("ratchet", card, second.Citation!, noGame: second.Family!.Name);

            Problems(onlyFirst, listed, WholeCards.PlayableCards, PlayedOnMain(main, [card]), _ => { })
                .Should().BeEmpty($"after the change that gives {first.Family!.Name} alone");
            Problems(WholeCards.NotPlayed, listed, WholeCards.PlayableCards, PlayedOnMain(main, []), _ => { })
                .Should().BeEmpty($"after the change that gives {second.Family!.Name} too");
        }
    }

    [Fact]
    public void ARowOfARefusedCardFails_SoThatItCannotComeBackUnplayed()
    {
        var problems = Problems(WholeCards.NotPlayed, Sorted([.. WholeCards.NotPlayed.Keys, "No Such Card"]),
            WholeCards.PlayableCards, new HashSet<string>(), _ => { });

        problems.Should().ContainSingle().Which.Should().StartWith("No Such Card:").And.Contain("refused");
    }

    [Fact]
    public void AnUnsortedOrDoubledRowFails()
    {
        var rows = Sorted([.. WholeCards.NotPlayed.Keys]);

        foreach (IReadOnlyList<string> listed in new[] { [.. rows.Reverse()], rows.Append(rows[^1]).ToArray() })
            Problems(WholeCards.NotPlayed, listed, WholeCards.PlayableCards, new HashSet<string>(), _ => { })
                .Should().ContainSingle().Which.Should().Contain("sorted");
    }

    /// <summary>The row waits for the cleanup, which can be days: the card it names stops being played (its family's game
    /// declines it, or its line moves to a family without one), and the row must not allow that.</summary>
    [Fact]
    public void ARowLeftBehindAllowsNothingWhenTheCardStopsBeingPlayed()
    {
        var card = WholeCards.Cards.First(name => WholeCards.LinesOf(name).Any(line => line.Family is not null));
        var family = WholeCards.LinesOf(card).First(line => line.Family is not null).Family!.Name;
        var games = WholeCards.LineGames.Where(game => game.Key != family).ToDictionary(game => game.Key, game => game.Value);
        var notPlayed = new Dictionary<string, IReadOnlyList<string>>(WholeCards.NotPlayed, StringComparer.Ordinal)
        {
            [card] = [.. WholeCards.Blockers(card, WholeCards.LinesOf(card), games)],
        };
        var main = MainWith(judge: "ratchet", card, citing: WholeCards.LinesOf(card).First(l => l.Family is not null).Citation!);

        var problems = Problems(notPlayed, Sorted([.. notPlayed.Keys]), WholeCards.PlayableCards,
            PlayedOnMain(main, notPlayed.Keys.Where(name => name == card)), _ => { });

        problems.Should().ContainSingle().Which.Should().StartWith(card + ":").And.Contain("main played it whole").And.Contain(family);
    }

    [Fact]
    public void MainPlayedAListedCard_UnlessItsOwnDataShowsOtherwise()
    {
        var noGame = FamilyRegistry.LineFamilies.First(f => !WholeCards.LineGames.ContainsKey(f.Name)
            && f.CitationNames.Contains(f.Name));
        var citing = $"{CardRecords.FamilyProofPrefix}{noGame.Name}()";

        PlayedOnMain(MainWith("ratchet", "A Card", citing), ["A Card"]).Should().Equal("A Card");
        PlayedOnMain(MainWith("ratchet", "A Card", citing, noGame: noGame.Name), ["A Card"]).Should().BeEmpty();
        PlayedOnMain(MainWith("ratchet", "A Card", citing, declined: "A Card"), ["A Card"]).Should().BeEmpty();
        PlayedOnMain(MainWith("-", "A Card", citing), ["A Card"]).Should().BeEmpty("that main failed on a row left behind");
        PlayedOnMain(null, ["A Card"]).Should().BeEmpty();

        // Only the citation the kit would play the line by counts: not a second one, and not one of line 0.
        var game = WholeCards.LineGames.Keys.First(name => FamilyRegistry.LineFamilies.Any(f => f.Name == name
            && f.CitationNames.Contains(name)));
        var both = MainWith("ratchet", "A Card", $"{CardRecords.FamilyProofPrefix}{game}()", noGame: noGame.Name,
            second: citing);
        PlayedOnMain(both, ["A Card"]).Should().Equal("A Card");
    }

    [Fact]
    public void AMainWhoseTableCannotBeReadIsNoPass()
    {
        var unread = () => PlayedOnMain(new Tree((NoLineGame, "# none\n")), ["A Card"]);

        unread.Should().Throw<InvalidOperationException>().WithMessage("*" + Tables + "*");
    }

    /// <summary><see cref="PlayedOnMain"/> asks nothing of a main that judges the list otherwise, so no later change of
    /// that column may leave the rows the cleanup has not taken yet unchecked.</summary>
    [Fact]
    public void TheListStaysAScheduledAllowance() =>
        Registered(Ratchet.Working)![3].Should().Be("ratchet", "the rows left behind are checked only while it is");

    private static Tree MainWith(string judge, string card, string citing, string? noGame = null, string? declined = null,
        string? second = null) => new(
        (Tables, $"wholecardlist\t{NotPlayedList}\t1\t{judge}\n"),
        (NoLineGame, noGame is null ? "# none\n" : noGame + "\n"),
        (DeclinedList, declined is null ? "# none\n" : $"a-family\t{declined}\n"),
        ($"{Records}/{CardRecords.FileName(card)}",
            CardRecords.Format(new CardRecord(card, "0000000000000000",
            [new CardRecordLine(1, second is null ? [citing] : [citing, second], "A line.")]))));

    private static string[] Sorted(string[] rows) => [.. rows.Order(StringComparer.Ordinal)];

    private sealed class Tree(params (string Path, string Text)[] files) : Ratchet.ITree
    {
        public string? Read(string path) => files.FirstOrDefault(file => file.Path == path).Text;

        public byte[] ReadBytes(string path) => throw new NotSupportedException();

        public IReadOnlyList<string> Files(string folder) =>
            [.. files.Select(file => file.Path).Where(path => path.StartsWith(folder + "/", StringComparison.Ordinal))];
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
        var problems = Problems(WholeCards.NotPlayed, [.. WholeCards.NotPlayed.Keys.Where(name => name != card)],
            WholeCards.PlayableCards, new HashSet<string>(), _ => { });

        problems.Should().ContainSingle().Which.Should().Contain(card).And.Contain("line ").And.Contain($"({family})")
            .And.Contain("no LineGame");
    }

    // What is wrong with the list: one line for each card not on it and not played, for each listed card that main played,
    // and for each row of a card that is no longer playable. A row of a card the kit plays is printed, not a problem.
    private static IReadOnlyList<string> Problems(IReadOnlyDictionary<string, IReadOnlyList<string>> notPlayed,
        IReadOnlyList<string> listed, IReadOnlySet<string> playable, IReadOnlySet<string> playedOnMain, Action<string> print)
    {
        var rows = listed.ToHashSet(StringComparer.Ordinal);
        foreach (var card in listed.Where(card => !notPlayed.ContainsKey(card) && playable.Contains(card)))
            print($"{card}: the kit plays it now: the scheduled cleanup removes its row.");
        return
        [
            .. notPlayed.Where(pair => !rows.Contains(pair.Key)).OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => "playable, not played whole and not listed: " + string.Join(" ", pair.Value)),
            .. listed.Where(card => playedOnMain.Contains(card) && notPlayed.ContainsKey(card))
                .Select(card => $"{card}: main played it whole, so its row allows nothing: " + string.Join(" ", notPlayed[card])),
            .. listed.Where(card => !playable.Contains(card))
                .Select(card => $"{card}: it is refused or left the pool: its row leaves the list."),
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
