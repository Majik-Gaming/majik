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
/// whose lines families read is listed or says why it needs one. Both lists only fall. Which cards are
/// played is <see cref="WholeCardListGuardTests"/>.</summary>
[Trait("Category", "Guard")]
public sealed class WholeCardGuardTests
{
    private const string NoLineGame = "Majik.Core.Api.Tests/WholeCards/whole-card-no-line-game.tsv";

    private const string PerCardTables = "Majik.Core.Api.Tests/WholeCards/whole-card-per-card-tables.tsv";

    private const string DeclinedList = "Majik.Core.Api.Tests/WholeCards/whole-card-declined.tsv";

    // Theory rows naming this many wholly family-read cards are a table; one or two are a named game.
    private const int Table = 3;

    // A first parameter with one of these names takes a family name or a trigger event id, never a card. The scan does
    // not make those rows: they were most of its time (#6171). TheRowsTheScanLeavesOutNameNoCard holds them to it.
    private static readonly string[] NoCardParameters = ["family", "on"];

    internal static IReadOnlyList<string> Listed(Ratchet.ITree tree, string path) =>
        [.. Ratchet.Rows(tree.Read(path)).Select(row => row[0])];

    // A table new with this guard: a tree without it has nothing to compare with.
    private static IEnumerable<string> Rises(string path) =>
        Ratchet.Rises(path, tree => Listed(tree.Read(path) is null ? Ratchet.Working : tree, path)
            .ToDictionary(name => name, _ => 1, StringComparer.Ordinal));

    [Fact]
    public void EveryFamilyHasALineGameOrIsListed()
    {
        var without = FamilyRegistry.LineFamilies.Select(f => f.Name)
            .Where(name => !WholeCards.LineGames.ContainsKey(name)).Order(StringComparer.Ordinal).ToList();

        Listed(Ratchet.Working, NoLineGame).Should().Equal(without,
            "a new family gives a LineGame; a family that gained one leaves " + NoLineGame);
    }

    /// <summary>Exact on main, so that <see cref="WholeCardListGuardTests"/> can tell which cards main played.</summary>
    [Fact]
    public void EveryLineAGameDeclinesIsListed() =>
        Ratchet.Rows(Ratchet.Working.Read(DeclinedList)).Select(row => string.Join('\t', row)).Should().Equal(
            WholeCards.Declined.Select(line => $"{line.Family}\t{line.Card}").Order(StringComparer.Ordinal),
            "a family's game that now plays a card takes its row out of " + DeclinedList + "; a game never gains a row");

    [Fact]
    public void TheListOfDeclinedLinesOnlyFalls() => Ratchet.Rises(DeclinedList,
        tree => Ratchet.Rows((tree.Read(DeclinedList) is null ? Ratchet.Working : tree).Read(DeclinedList))
            .ToDictionary(row => string.Join('|', row), _ => 1, StringComparer.Ordinal)).Should().BeEmpty();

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
    public void TheRowsTheScanLeavesOutNameNoCard() =>
        typeof(WholeCardGuardTests).Assembly.GetTypes().Where(type => !type.IsAbstract)
            .SelectMany(type => CardRows(type, namingNoCard: true).Where(CardRecords.All.ContainsKey)
                .Select(card => $"{NameOf(type)}: {card}"))
            .Should().BeEmpty($"a theory whose rows start with a card does not call that parameter {string.Join(" or ", NoCardParameters)}");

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
                && type != typeof(DeckValidation.CharacteristicsInAGameTestsSecondHalf)
                && !type.IsDefined(typeof(PlaysFamilyAttribute), inherit: false)
                && !type.GetMethods().Any(method => method.IsDefined(typeof(ProvesFamilyAttribute))))
            .Where(type => CardRows(type).Where(read.Contains).Distinct(StringComparer.Ordinal).Take(Table).Count() == Table)
            .Select(NameOf)
            .Order(StringComparer.Ordinal)];
    }

    private static string NameOf(Type type) => type.FullName!["Majik.Core.Api.Tests.".Length..];

    // The first argument of each theory row, where it is a string. A theory that takes something else is not asked for
    // its rows: making them can be the slowest part of a test.
    private static IEnumerable<string> CardRows(Type type, bool namingNoCard = false)
    {
        // The tables are counted over every card, also in a filtered card run (tools/card-guards.sh).
        using var everyCard = CardFilter.EveryCard();
        foreach (var method in type.GetMethods())
        {
            if (!method.IsDefined(typeof(TheoryAttribute))
                || method.GetParameters() is not [{ ParameterType: var first, Name: var name }, ..]
                || (first != typeof(string) && first != typeof(object))
                || NoCardParameters.Contains(name) != namingNoCard) continue;
            foreach (var row in method.GetCustomAttributes<DataAttribute>().SelectMany(data => data.GetData(method)))
                if (row is [string card, ..]) yield return card;
        }
    }
}
