using System.Reflection;
using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;
using Xunit.Sdk;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>Every family has a line game or is listed as not having one, and every test class with its own table of cards
/// whose lines families read is listed. Both lists only fall.</summary>
[Trait("Category", "Guard")]
public sealed class WholeCardGuardTests
{
    private const string NoLineGame = "Majik.Core.Api.Tests/WholeCards/whole-card-no-line-game.tsv";

    private const string PerCardTables = "Majik.Core.Api.Tests/WholeCards/whole-card-per-card-tables.tsv";

    // Theory rows naming this many wholly family-read cards are a table; one or two are a named game.
    private const int Table = 3;

    private static IReadOnlyList<string> Listed(Ratchet.ITree tree, string path) =>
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

    [Fact]
    public void NoNewPerCardTableOfLinesAFamilyReads()
    {
        var tables = PerCardTableClasses();

        tables.Should().Contain("Families.OrdinaryCreatureAuraInAGameTests", "the scan sees a known table");
        Listed(Ratchet.Working, PerCardTables).Should().Equal(tables,
            "a card whose lines families read is played by WholeCards, so a new theory needs no rows for it; "
            + "a table that is gone leaves " + PerCardTables);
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
        const string root = "Majik.Core.Api.Tests.";
        return [.. typeof(WholeCardGuardTests).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.Namespace != typeof(WholeCards).Namespace
                && type != typeof(DeckValidation.CharacteristicsInAGameTests)
                && !type.IsDefined(typeof(PlaysFamilyAttribute), inherit: false)
                && !type.GetMethods().Any(method => method.IsDefined(typeof(ProvesFamilyAttribute))))
            .Where(type => CardRows(type).Where(read.Contains).Distinct(StringComparer.Ordinal).Take(Table).Count() == Table)
            .Select(type => type.FullName![root.Length..])
            .Order(StringComparer.Ordinal)];
    }

    // The first argument of each theory row, where it is a string.
    private static IEnumerable<string> CardRows(Type type) => type.GetMethods()
        .Where(method => method.IsDefined(typeof(TheoryAttribute)))
        .SelectMany(method => method.GetCustomAttributes<DataAttribute>().SelectMany(data => data.GetData(method)))
        .Select(row => row is [string card, ..] ? card : null)
        .OfType<string>();
}
