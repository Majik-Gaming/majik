using FluentAssertions;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>#5889 — the <c>unlocks</c> column of <c>next.tsv</c> counts the refused cards a unit alone would make playable.</summary>
[Trait("Category", "Guard")]
public sealed class CatalogUnlocksTests
{
    private static readonly HashSet<string> Units =
        new(StringComparer.Ordinal) { "family:a", "row:b", "node:flying", CatalogUnlocks.Definition };

    private static CatalogUnlocks.Line Open(string unit, params string[] nodes) =>
        new(Proved: false, Read: false, [new CatalogUnlocks.LineRow(unit, FamilyProved: false, nodes)]);

    private static CatalogUnlocks.Card Refused(params CatalogUnlocks.Line[] lines) =>
        CatalogUnlocks.Of("Card", needsDefinition: false, held: false, lines);

    [Fact]
    public void AUnitWhoseCardsAreAllPlayable_UnlocksNothing()
    {
        // A playable card is not among the refused, so a unit it prints has nothing to count.
        var tally = CatalogUnlocks.Count([], Units);
        tally.Of("family:a").Should().Be(0);
        tally.Pairs.Should().BeEmpty();
    }

    [Fact]
    public void ARefusedCardWithEveryOpenLineInOneUnit_IsCountedForIt()
    {
        var tally = CatalogUnlocks.Count([Refused(Open("family:a"), Open("family:a"))], Units);
        tally.Of("family:a").Should().Be(1);
    }

    [Fact]
    public void ACardBlockedByTwoUnits_CountsForNeitherAlone_AndForThePair()
    {
        var card = Refused(Open("family:a", "node:other"), Open("row:b", "node:flying"));
        var tally = CatalogUnlocks.Count([card], Units);
        tally.Of("family:a").Should().Be(0);
        tally.Of("row:b").Should().Be(0);
        tally.Of("node:flying").Should().Be(0, "its open lines need two node readings");
        tally.Pairs.Should().Equal(("family:a", "row:b", 1));
    }

    [Fact]
    public void ACardBlockedOnlyByItsDefinition_IsTheDefinitionUnits()
    {
        // Its line is one a family's proof would claim: nothing but the definition is left.
        var card = CatalogUnlocks.Of("Card", needsDefinition: true, held: false,
            [new(Proved: false, Read: true, [new CatalogUnlocks.LineRow("family:a", FamilyProved: false, ["node:flying"])])]);
        var tally = CatalogUnlocks.Count([card], Units);
        tally.Of(CatalogUnlocks.Definition).Should().Be(1);
        tally.Of("family:a").Should().Be(0);
        tally.Of("node:flying").Should().Be(0);
    }

    [Fact]
    public void ACardWithNoDefinitionAndAnOpenLine_CountsForNeither()
    {
        var card = CatalogUnlocks.Of("Card", needsDefinition: true, held: false, [Open("family:a", "node:flying")]);
        var tally = CatalogUnlocks.Count([card], Units);
        tally.Unlocks.Should().BeEmpty();
        tally.Pairs.Should().Equal((CatalogUnlocks.Definition, "family:a", 1));
    }

    [Fact]
    public void AHeldCard_CountsForNothing()
    {
        var card = CatalogUnlocks.Of("Card", needsDefinition: false, held: true, [Open("family:a", "node:flying")]);
        var tally = CatalogUnlocks.Count([card], Units);
        tally.Unlocks.Should().BeEmpty();
        tally.Pairs.Should().BeEmpty();
    }

    [Fact]
    public void AProvedOrReadLine_IsNoBlocker_AndAFamilyProvedRowNeedsNoUnit()
    {
        var card = Refused(
            new(Proved: true, Read: false, [new CatalogUnlocks.LineRow("row:b", FamilyProved: false, ["node:x"])]),
            new(Proved: false, Read: true, [new CatalogUnlocks.LineRow("row:b", FamilyProved: false, ["node:x"])]),
            new(Proved: false, Read: false,
            [
                new CatalogUnlocks.LineRow("row:b", FamilyProved: true, ["node:x"]),
                new CatalogUnlocks.LineRow("family:a", FamilyProved: false, ["node:flying"]),
            ]));
        card.Rows.Should().Equal("family:a");
        card.Nodes.Should().Equal("node:flying");
        card.Held.Should().BeFalse();
    }

    [Fact]
    public void AnOpenLineNoUnitWouldProve_HoldsTheCard()
    {
        var card = Refused(new CatalogUnlocks.Line(Proved: false, Read: false,
            [new CatalogUnlocks.LineRow("family:a", FamilyProved: true, [])]), Open("row:b"));
        card.Held.Should().BeTrue();
    }

    [Fact]
    public void ARowOfNoUnit_BlocksTheUnitBesideIt()
    {
        var tally = CatalogUnlocks.Count([Refused(Open("family:a"), Open("one-off:1234"))], Units);
        tally.Unlocks.Should().BeEmpty();
        tally.Pairs.Should().BeEmpty();
    }
}
