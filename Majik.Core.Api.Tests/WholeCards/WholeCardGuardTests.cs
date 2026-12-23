using System.Reflection;
using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>Marks a test class whose theories have rows for three or more cards families read, where the rows are needed:
/// <paramref name="why"/> says what they show that playing each printed line of the card does not (an interaction, a
/// refusal, a cost). "Every line of these cards works" is no such reason: that is <see cref="WholeCards"/>.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class OwnCardRowsAttribute(string why) : Attribute
{
    public string Why { get; } = why;
}

/// <summary>Every family has a line game or is listed as not having one, and every test class with its own table of cards
/// whose lines families read is listed or says why it needs one. Both lists only fall.</summary>
[Trait("Category", "Guard")]
public sealed class WholeCardGuardTests
{
    private const string NoLineGame = "Majik.Core.Api.Tests/WholeCards/whole-card-no-line-game.tsv";

    private const string NotPlayedList = "Majik.Core.Api.Tests/WholeCards/whole-card-not-played.tsv";

    private const string Switch = "MAJIK_UPDATE_WHOLE_CARD_LIST";

    private const string HowToClear = "A playable card must be played whole (\"Cards cannot be playable if some of their "
        + "abilities do not work\"). For a card named as newly playable: give each family it names a LineGame (a static "
        + "property `public static IPlaysLine LineGame` on the family's [PlaysFamily] test class, see docs/reference/proofs.md), "
        + "or leave the card refused. Never add a card to " + NotPlayedList + ". For a card the kit now plays or that is refused: "
        + "remove its row, with " + Switch + "=1 tools/test-slot.sh -- dotnet test Majik.Core.Api.Tests --filter "
        + "\"FullyQualifiedName~WholeCardGuardTests.EveryPlayableCardIsPlayedWholeOrListed\"";

    private const string PerCardTables = "Majik.Core.Api.Tests/WholeCards/whole-card-per-card-tables.tsv";

    // Theory rows naming this many wholly family-read cards are a table; one or two are a named game.
    private const int Table = 3;

    private static IReadOnlyList<string> Listed(Ratchet.ITree tree, string path) =>
        [.. Ratchet.Rows(tree.Read(path)).Select(row => row[0])];

    // A table new with this guard: a tree without it has nothing to compare with.
    private static IEnumerable<string> Rises(string path) =>
        Ratchet.Rises(path, tree => Listed(tree.Read(path) is null ? Ratchet.Working : tree, path)
            .ToDictionary(name => name, _ => 1, StringComparer.Ordinal));

    /// <summary>A card that is newly playable is on no list, so it is played, or this fails and says what stops it.</summary>
    [Fact]
    public void EveryPlayableCardIsPlayedWholeOrListed()
    {
        var notPlayed = WholeCards.NotPlayed;
        if (Environment.GetEnvironmentVariable(Switch) == "1") Write(notPlayed.Keys);

        Problems(notPlayed, Listed(Ratchet.Working, NotPlayedList)).Should().BeEmpty(HowToClear);
    }

    [Fact]
    public void TheListOfCardsNotPlayedOnlyFalls() =>
        Rises(NotPlayedList).Should().BeEmpty("never add a card to this list: " + HowToClear);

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
        var problems = Problems(WholeCards.NotPlayed, [.. Listed(Ratchet.Working, NotPlayedList).Where(name => name != card)]);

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
                .Select(pair => "newly playable and not played whole: " + string.Join(" ", pair.Value)),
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
            + "WholeCardGuardTests with " + Switch + "=1.\n"
            + string.Concat(notPlayed.Order(StringComparer.Ordinal).Select(card => card + "\n")));
    }

    [Fact]
    public void EveryFamilyHasALineGameOrIsListed()
    {
        var without = FamilyRegistry.LineFamilies.Select(f => f.Name)
            .Where(name => !WholeCards.LineGames.ContainsKey(name)).Order(StringComparer.Ordinal).ToList();

        Listed(Ratchet.Working, NoLineGame).Should().Equal(without,
            "a new family gives a LineGame; a family that gained one leaves " + NoLineGame);
    }

    [Fact]
    public void NoNewPerCardTableOfLinesAFamilyReads()
    {
        var tables = PerCardTableClasses();

        tables.Should().Contain("Families.OrdinaryCreatureAuraInAGameTests", "the scan sees a known table");
        var listed = Listed(Ratchet.Working, PerCardTables);
        var reasons = typeof(WholeCardGuardTests).Assembly.GetTypes()
            .Where(type => type.IsDefined(typeof(OwnCardRowsAttribute), inherit: false))
            .ToDictionary(NameOf, type => type.GetCustomAttribute<OwnCardRowsAttribute>()!.Why, StringComparer.Ordinal);

        tables.Except(listed).Except(reasons.Keys).Should().BeEmpty(
            $"a card whose lines families read is played by WholeCards. If the rows of {Table} or more such cards show something "
            + "else, put [OwnCardRows(\"what they show\")] on the class");
        listed.Except(tables).Should().BeEmpty("a table that is gone leaves " + PerCardTables);
        listed.Should().OnlyHaveUniqueItems().And.BeInAscendingOrder(StringComparer.Ordinal);
        reasons.Keys.Except(tables).Should().BeEmpty("[OwnCardRows] is only for a class with such rows");
        reasons.Keys.Intersect(listed).Should().BeEmpty("a listed class that gives its reason leaves " + PerCardTables);
        reasons.Where(reason => string.IsNullOrWhiteSpace(reason.Value)).Should().BeEmpty("the attribute says why");
    }

    [Fact]
    public void TheListOfFamiliesWithoutALineGameOnlyFalls() => Rises(NoLineGame).Should().BeEmpty();

    [Fact]
    public void TheListOfPerCardTablesOnlyFalls() => Rises(PerCardTables).Should().BeEmpty();

    /// <summary>The test classes, other than a family's own games and proofs, the kit and the line 0 proof, whose theories have rows for
    /// at least <see cref="Table"/> cards of which families read every printed line.</summary>
    private static List<string> PerCardTableClasses()
    {
        var read = CardRecords.All.Where(pair => pair.Value.Lines.Any(l => l.Line > 0)
                && pair.Value.Lines.Where(l => l.Line > 0).All(l =>
                    l.ProvedBy.Any(p => p.StartsWith(CardRecords.FamilyProofPrefix, StringComparison.Ordinal))))
            .Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
        return [.. typeof(WholeCardGuardTests).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.Namespace != typeof(WholeCards).Namespace
                && type != typeof(DeckValidation.CharacteristicsInAGameTests)
                && !type.IsDefined(typeof(PlaysFamilyAttribute), inherit: false)
                && !type.GetMethods().Any(method => method.IsDefined(typeof(ProvesFamilyAttribute))))
            .Where(type => CardRows(type).Where(read.Contains).Distinct(StringComparer.Ordinal).Take(Table).Count() == Table)
            .Select(NameOf)
            .Order(StringComparer.Ordinal)];
    }

    private static string NameOf(Type type) => type.FullName!["Majik.Core.Api.Tests.".Length..];

    // The first argument of each theory row, where it is a string. A theory that takes something else is not asked for
    // its rows: making them can be the slowest part of a test.
    private static IEnumerable<string> CardRows(Type type) => type.GetMethods()
        .Where(method => method.IsDefined(typeof(TheoryAttribute))
            && method.GetParameters() is [{ ParameterType: var first }, ..] && (first == typeof(string) || first == typeof(object)))
        .SelectMany(method => method.GetCustomAttributes<DataAttribute>().SelectMany(data => data.GetData(method)))
        .Select(row => row is [string card, ..] ? card : null)
        .OfType<string>();
}
