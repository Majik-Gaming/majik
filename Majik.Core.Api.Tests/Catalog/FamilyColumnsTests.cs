using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>#6172 — the rules, partitions, reader and games columns of <c>families.tsv</c> are read from the code.</summary>
[Trait("Category", "Guard")]
public sealed class FamilyColumnsTests
{
    private static readonly IReadOnlyList<Type> Games = FamilyLines.Sources;

    [Fact]
    public void ACitationName_FindsTheReaderThatCitesUnderIt()
    {
        var columns = FamilyColumns.Of(FamilyRegistry.LineFamilies, Games)("treasure");

        columns.Reader.Should().Be(nameof(PredefinedTokenFamily));
        columns.Rules.Should().Be(string.Join("; ", FamilyRegistry.Reader<PredefinedTokenFamily>().Info.Rules));
        columns.Games.Should().NotBe(FamilyColumns.None);
    }

    [Fact]
    public void ARegisteredNameTakesPrecedenceOverAnotherReadersCitationAlias()
    {
        var broader = FamilyRegistry.Reader<ZoneKeywordFamily>();
        var cycling = FamilyRegistry.Reader<CyclingFamily>();
        broader.CitationNames.Should().Contain(cycling.Name);

        var of = FamilyColumns.Of([broader, cycling], Games);
        of(cycling.Name).Reader.Should().Be(nameof(CyclingFamily));
        of(cycling.Name).Games.Should().Be(nameof(CyclingLinesInAGameTests));
    }

    [Fact]
    public void AFamilyWithNoPartitions_ShowsAnEmptyColumn_AndOneWithPartitionsJoinsThem()
    {
        var of = FamilyColumns.Of(FamilyRegistry.LineFamilies, Games);
        var plain = FamilyRegistry.LineFamilies.First(f => f.Info.Partitions.Count == 0);
        var split = FamilyRegistry.LineFamilies.First(f => f.Info.Partitions.Count > 1);

        of(plain.Name).Partitions.Should().BeEmpty();
        of(split.Name).Partitions.Should().Be(string.Join("; ", split.Info.Partitions));
    }

    [Theory]
    [InlineData("candidate")]
    [InlineData("unique")]
    [InlineData("a-name-no-reader-registers")]
    public void ARowWithNoRegisteredReader_ShowsDashes(string family) =>
        FamilyColumns.Of(FamilyRegistry.LineFamilies, Games)(family)
            .Should().Be(new FamilyColumns.Columns("-", "-", "-", "-"));

    [Fact]
    public void EveryRegisteredName_HasRulesAReaderAndGames()
    {
        var of = FamilyColumns.Of(FamilyRegistry.LineFamilies, Games);
        foreach (var name in FamilyRegistry.LineFamilies.SelectMany(f => f.CitationNames.Append(f.Name)).Distinct())
        {
            var columns = of(name);
            columns.Rules.Should().NotBeNullOrEmpty($"{name} rests on rules");
            columns.Reader.Should().EndWith("Family", $"{name} has a reader").And.NotBe(FamilyColumns.None);
            columns.Games.Should().NotBe(FamilyColumns.None, $"{name} has a [PlaysFamily] class");
        }
    }

    [Fact]
    public void ARemovedFamily_LosesItsReaderAndGames_AndNoDocumentChanges()
    {
        var removed = FamilyRegistry.Reader<DrawCardsFamily>();
        var without = FamilyRegistry.LineFamilies.Where(f => f != removed).ToList();

        FamilyColumns.Of(without, Games)(removed.Name).Should().Be(new FamilyColumns.Columns("-", "-", "-", "-"));
        FamilyColumns.Of(FamilyRegistry.LineFamilies, Games)(removed.Name).Reader.Should().Be(nameof(DrawCardsFamily));
    }

    [Fact]
    public void ARenamedFamily_ShowsTheNewNameWithTheSameReaderType()
    {
        var renamed = new Renamed("renamed-sample");
        var readers = FamilyRegistry.LineFamilies.Append(renamed).ToList();

        var of = FamilyColumns.Of(readers, Games);
        of("renamed-sample").Reader.Should().Be(nameof(Renamed));
        of("renamed-sample").Rules.Should().Be("CR 100.1");
        of("renamed-sample").Games.Should().Be("-", "no game class declares the new name yet");
        of("old-sample").Reader.Should().Be("-");
    }

    private sealed class Renamed(string name) : WholeLineFamily(name, "CR 100.1")
    {
        protected override LineReading? ReadLine(string text, CardEntity? card) => null;

        protected override string? PrintLine(LineReading reading) => null;
    }
}
