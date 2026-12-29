using FluentAssertions;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

[Trait("Category", "Guard")]
public sealed class CatalogPartPlanTests
{
    private static CatalogUnlocks.Line Open(int number, string row, string unit, params string[] nodes) =>
        new(false, false, [new(unit, false, nodes, row)], number);

    private static CatalogUnlocks.Card Need(string name, params CatalogUnlocks.Line[] lines) =>
        CatalogUnlocks.Of(name, needsDefinition: false, held: false, lines);

    [Fact]
    public void OneSharedPairBeatsSingletons_AndFinishesOnItsSecondPart()
    {
        var cards = new[]
        {
            Need("One", Open(1, "r1", "row:r1", "a"), Open(2, "r2", "family:b", "b")),
            Need("Two", Open(1, "r1", "row:r1", "a"), Open(2, "r2", "family:b", "b")),
            Need("Three", Open(1, "r3", "row:r3", "b", "a")),
            Need("Four", Open(1, "r4", "row:r4", "c")),
        };
        var plan = CatalogPartPlan.Build(cards);
        plan.Parts.Should().Equal(new CatalogPartPlan.Part("a", 0, 0, 0),
            new CatalogPartPlan.Part("b", 3, 3, 0), new CatalogPartPlan.Part("c", 1, 4, 1));
        plan.RowRanks.Should().Contain("row:r1", 1).And.Contain("family:b", 2).And.Contain("row:r3", 1);
        var again = CatalogPartPlan.Build(cards.Reverse());
        again.Parts.Should().Equal(plan.Parts);
        again.RowRanks.Should().BeEquivalentTo(plan.RowRanks);
    }

    [Fact]
    public void HeldDefinitionsAndKnownReadingsDoNotGetFreeCredit()
    {
        var witnessed = new HashSet<string>(StringComparer.Ordinal) { "flying" };
        var known = CatalogUnlocks.Of("Known", false, false, [Open(1, "r1", "row:r1", "flying")], witnessed);
        var mixed = CatalogUnlocks.Of("Mixed", false, false, [Open(1, "r2", "family:a", "a", "flying")], witnessed);
        var held = Need("Held", Open(1, "r3", "row:r3", "a")) with { Holds = CatalogUnlocks.Hold.Characteristics };
        var definition = CatalogUnlocks.Of("Definition", true, false, []);
        var unwired = CatalogUnlocks.Of("Unwired", false, false,
            [new(false, true, [new("row:r5", true, ["flying"], "r5")], 1), Open(2, "r6", "row:r6", "a")], witnessed, shell: true);
        var plan = CatalogPartPlan.Build([known, mixed, held, definition, unwired]);

        plan.Parts.Should().Equal(new CatalogPartPlan.Part("a", 1, 1, 1));
        known.Missing.Should().BeEmpty();
        known.Nodes.Should().Equal("flying");
        mixed.Missing.Should().Equal("a");
        mixed.OpenLines.Should().ContainSingle().Which.Rows.Should().ContainSingle().Which.Id.Should().Be("r2");
        definition.OpenLines.Should().BeEmpty();
        unwired.NeedsWiring.Should().BeTrue();
        unwired.OpenLines.Where(l => l.NamesUnbuiltText).Should().ContainSingle().Which.Number.Should().Be(1);
        plan.RowRanks.Should().ContainSingle().Which.Key.Should().Be("family:a");
    }

    [Fact]
    public void NeedsListsEachOpenLineById_EvenWithoutAnUnknownReading()
    {
        var witnessed = new HashSet<string>(StringComparer.Ordinal) { "node:flying" };
        var known = CatalogUnlocks.Of("First", false, false, [Open(1, "r1", "row:r1", "node:flying")], witnessed);
        var held = CatalogUnlocks.Of("Second", false, true,
            [Open(2, "r2", "family:b", "node:b", "node:flying"), Open(3, "r3", "row:r3", "node:a")], witnessed)
            with { Exceptions = ["family-b #1"] };
        var definition = CatalogUnlocks.Of("Third", true, false, []);

        var report = CatalogWorkReports.Needs([definition, known, held]);
        var lines = report.Split('\n');
        lines[1].Should().Be("First\tno\t\tno\t1\t1=r1\t\t1=\t\tno\tyes");
        lines[2].Should().Be("Second\tyes\tfamily-b #1\tno\t2\t2=r2|3=r3\ta,b\t2=b|3=a\t\tno\tno");
        lines[3].Should().Be("Third\tno\t\tyes\t0\t\t\t\t\tno\tno");
        CatalogWorkReports.Needs([held, definition, known]).Should().Be(report);
    }

    [Fact]
    public void ACardWithAReadingToBuildIsNotListedAgainUnderPerCardProof()
    {
        var witnessed = new HashSet<string>(StringComparer.Ordinal) { "known" };
        CatalogUnlocks.Card Own(string name, string node) => CatalogUnlocks.Of(name, false, false,
            [new(false, false, [new("row:r1", false, [node], "r1", OwnProved: true)], 1)], witnessed);

        var group = AbilityCatalog.RefusalGroups([Own("Proof only", "known"), Own("Needs a reading", "unknown")])
            .Should().ContainSingle().Which;

        group.Id.Should().Be("refusal:per-card-proof");
        group.Cards.Should().Be(1);
    }

    [Fact]
    public void TheExampleIsTheUsualPrintedLine()
    {
        AbilityCatalog.Occurrence On(string card, string printed) => new(card, 1, printed, default);

        CatalogWorkReports.Example([On("A", "Madness {0}"), On("B", "Madness {1}{R}"), On("C", "Madness {1}{R}")])
            .Should().Be("Madness {1}{R}");
        CatalogWorkReports.Example([On("A", "Draw two cards."), On("B", "Draw a card.")])
            .Should().Be("Draw a card.");
    }

    [Fact]
    public void RepeatedReadingsGiveOneFinish_AndTheTailStillCountsLastParts()
    {
        var cards = new[]
        {
            Need("One", Open(1, "r1", "row:r1", "a"), Open(2, "r2", "row:r2", "a", "b")),
            Need("Two", Open(1, "r3", "row:r3", "a")),
            Need("Three", Open(1, "r4", "row:r4", "c")),
        };
        var plan = CatalogPartPlan.Build(cards, lookaheadLimit: 1);
        plan.Parts.Should().Equal(new CatalogPartPlan.Part("a", 1, 1, 1),
            new CatalogPartPlan.Part("c", 1, 2, 1), new CatalogPartPlan.Part("b", 1, 3, 0));
        plan.RowRanks.Should().Contain("row:r1", 1).And.Contain("row:r2", 1);
    }

    [Fact]
    public void ANewPairCanBecomeBest_WhenTheFirstPickLeavesTwoPartsOnItsCards()
    {
        var cards = new[]
        {
            Need("One", Open(1, "r", "row:r", "a")),
            Need("Two", Open(1, "r", "row:r", "a")),
            Need("Three", Open(1, "r", "row:r", "a")),
            Need("Four", Open(1, "r", "row:r", "a", "b", "c")),
            Need("Five", Open(1, "r", "row:r", "a", "b", "c")),
            Need("Six", Open(1, "r", "row:r", "a", "b", "c")),
            Need("Seven", Open(1, "r", "row:r", "d")),
        };
        var plan = CatalogPartPlan.Build(cards);
        plan.Parts.Select(p => (p.Id, p.Finishes)).Should().Equal(("a", 3), ("b", 0), ("c", 3), ("d", 1));
    }
}
