using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

/// <summary>
/// Semantic checks on the full catalog calculated from the pool, records and family readers.
/// </summary>
[Trait("Category", "Guard")]
public sealed class AbilityCatalogGuardTests
{
    internal static IEnumerable<string> StaleFiles(string folder, IEnumerable<(string Name, string Text)> files) =>
        files.Where(f => !File.Exists(Path.Combine(folder, f.Name))
            || File.ReadAllText(Path.Combine(folder, f.Name)).ReplaceLineEndings("\n") != f.Text).Select(f => f.Name);

    [Fact]
    public void NormalisingARow_ChangesOnlyTheOwnNameNumbersAndManaCosts()
    {
        string N(string line, params string[] names) => RowNormaliser.Normalise(line, names);
        N("Ward {1}").Should().Be("Ward {M}").And.Be(N("Ward {2}")).And.NotBe(N("Ward {X}"));
        N("Ward {X}").Should().Be("Ward {X}");
        N("{X}{R}, {T}: Draw a card.").Should().Be("{X}{M}, {T}: Draw a card.").And.NotBe(N("{2}{R}, {T}: Draw a card."));
        N("{1}{X}{X}: Draw a card.").Should().Be("{M}{X}{X}: Draw a card.");
        N("Grizzly Bears deals X damage to any target.", "Grizzly Bears").Should().Be("~ deals X damage to any target.")
            .And.NotBe(N("Grizzly Bears deals 3 damage to any target.", "Grizzly Bears"));
        N("This creature enters with X +1/+1 counters on it.").Should().NotBe(N("This creature enters with three +1/+1 counters on it."));
        N("Draw X cards.").Should().NotBe(N("Draw two cards."));
        N("Equip {3}").Should().Be(N("Equip {1}"));
        N("Equip Knight {1}").Should().NotBe(N("Equip {1}"));
        N("Ward—Pay 3 life.").Should().Be("Ward—Pay N life.").And.NotBe(N("Ward {2}"));
        N("Swampcycling {2}").Should().NotBe(N("Cycling {2}"));
        N("Grizzly Bears deals 3 damage to any target.", "Grizzly Bears").Should().Be("~ deals N damage to any target.");
        N("Creatures you control get +1/+1.").Should().NotBe(N("Creatures you control get -1/-1."));
        N("{T}: Add {G}.").Should().Be("{T}: Add {G}.").And.NotBe(N("{T}: Add {R}."));
        N("{2}{R}, {T}: Add {R}{G}.").Should().Be("{M}, {T}: Add {R}{G}.");
        N("{W/P}{2/U} Draw a card.").Should().Be("{M} Draw a card.");
        N("Draw two cards.").Should().Be(N("Draw three cards.")).And.Be(N("Draw 4 cards."));
        N("Two target creatures each get +X/+X.").Should().NotBe(N("Three target creatures each get +2/+2."));
        N("Two target creatures each get +1/+1.").Should().Be(N("Three target creatures each get +2/+2."));
        N("Draw two cards.").Should().NotBe(N("Discard two cards."));
    }

    [Fact]
    public void AKeywordList_IsOneAbilityPerKeyword()
    {
        RowNormaliser.Abilities("Flying, lifelink").Should().Equal("Flying", "Lifelink");
        RowNormaliser.Abilities("Flying").Should().Equal("Flying");
        RowNormaliser.Abilities("Flying, first strike, ward {2}").Should().Equal("Flying", "First strike", "Ward {2}");
        RowNormaliser.Abilities("Protection from red, from blue").Should().Equal("Protection from red, from blue");
        RowNormaliser.Abilities("Draw a card, then discard a card.").Should().Equal("Draw a card, then discard a card.");
    }

    [Fact]
    public void ARow_SplitsIntoTypedNodes_AndAnUncuttableRowIsOneLineNode()
    {
        static string[] Of(string row, string kind) =>
            [.. NodeSplitter.Split(row, kind).Select(n => n.Kind + " " + n.Reading).OrderBy(x => x, StringComparer.Ordinal)];
        Of("Flying", "keyword").Should().Equal("keyword Flying");
        Of("When ~ enters, draw a card.", "triggered").Should().Equal("effect Draw a <F>", "filter card", "trigger When ~ enters");
        Of("{T}, Sacrifice ~: Destroy target artifact.", "activated").Should()
            .Equal("cost Sacrifice ~", "cost {T}", "effect Destroy target <F>", "filter artifact");
        Of("Target creature gets +N/+N until end of turn.", "spell").Should()
            .Equal("duration until end of turn", "effect <F> gets +N/+N <DUR>", "filter target creature");
        Of("Creatures you control gain flying and haste.", "static").Should()
            .Contain("granted keyword flying").And.Contain("granted keyword haste");
        Of("Choose one —", "spell").Should().Equal("modal Choose one —");
        NodeSplitter.Split("", "static").Should().Equal([(NodeSplitter.Line, "")]);
        NodeSplitter.Split(".", "static").Should().Equal([(NodeSplitter.Line, ".")]);
    }

    [Fact]
    public void EveryNodeReading_IsOnACardAndEveryLineHasANode()
    {
        var result = AbilityCatalog.Build();
        result.Nodes.Should().OnlyContain(n => n.Cards >= 1 && n.Reading.Length > 0 || n.Kind == NodeSplitter.Line);
        result.Nodes.Select(n => n.Id).Should().OnlyHaveUniqueItems();
        result.Rows.Select(r => r.Id).Should().OnlyHaveUniqueItems();
        result.Rows.Should().OnlyContain(r => r.Id == RowNormaliser.RowId(r.Text) && result.Index.Rows[r.Text].Count > 0);
        result.Nodes.Should().OnlyContain(n => n.Id == RowNormaliser.RowId(n.Kind + "\t" + n.Reading)
            && result.Index.Nodes[ValueTuple.Create(n.Kind, n.Reading)].Count > 0);
        // The two measures are of the same pool: the summary's rows at k cards never cover more than all cards with text.
        result.Summary.Where(m => m.Metric.StartsWith("cards wholly covered", StringComparison.Ordinal))
            .Should().OnlyContain(m => m.Done <= m.Total);
    }

    [Theory]
    [InlineData("Flying", "Storm Crow", "Wind Drake", true)] // a family reads every line
    [InlineData("Hexproof", "Angler Turtle", "Arboretum Elemental", true)] // a family reads every line
    [InlineData("Shroud", "Algae Gharial", "Argothian Enchantress", true)] // a family reads both keyword lines
    [InlineData("Phasing", "Sandbar Crocodile", "Teferi's Isle", false)] // one identical candidate row
    [InlineData("Haste", "Raging Goblin", "Resilient Roadrunner", false)] // a family row; "Haste, protection from Coyotes" is not read
    public void AKeywordReadingWithAnEquivalentRowUnit_IsRankedOnce(string reading, string first, string second, bool readWhole)
    {
        var pool = AbilityCatalog.Pool().Where(c => c.Name == first || c.Name == second).ToList();
        var result = AbilityCatalog.Build(pool, new AbilityCatalog.Owners());
        var node = result.Nodes.Should().ContainSingle(n => n.Kind == NodeSplitter.Keyword && n.Reading == reading).Which;
        var row = result.Rows.Should().ContainSingle(r => r.Text == reading).Which;
        var unit = row.Family.StartsWith("candidate:", StringComparison.Ordinal) ? "row:" + row.Id : "family:" + row.Family;

        node.Cards.Should().Be(2);
        row.Cards.Should().Be(2);
        if (readWhole) node.Status.Should().BeOneOf(AbilityCatalog.ReaderExists, AbilityCatalog.FamilyProved);
        else node.Status.Should().BeOneOf(AbilityCatalog.Implemented, AbilityCatalog.NotStarted);
        // A done row leaves the list once its family is proved; the node unit is never listed beside it.
        if (row.Done) result.Next.Should().NotContain(u => u.Id == unit);
        else result.Next.Should().ContainSingle(u => u.Id == unit && u.Cards == 2);
        result.Next.Should().NotContain(u => u.Id == "node:" + node.Id);
    }

    [Fact]
    public void AKeywordReadingWithAnUncoveredLevelBand_KeepsItsNodeUnit()
    {
        var pool = AbilityCatalog.Pool().Where(c => c.Name is "Storm Crow" or "Coralhelm Commander").ToList();
        var result = AbilityCatalog.Build(pool, new AbilityCatalog.Owners());
        var node = result.Nodes.Should().ContainSingle(n => n.Kind == NodeSplitter.Keyword && n.Reading == "Flying").Which;

        node.Status.Should().BeOneOf(AbilityCatalog.Implemented, AbilityCatalog.NotStarted);
        result.Next.Should().Contain(u => u.Id == "node:" + node.Id);
    }

    [Fact]
    public void AnXAndAFixedNumber_AreTwoRows_AndNoRowMixesThem()
    {
        var result = AbilityCatalog.Build();
        var rows = result.Rows.Select(r => r.Text).ToHashSet();
        rows.Should().Contain("~ deals X damage to any target.").And.Contain("~ deals N damage to any target.");
        rows.Should().Contain("Draw X cards.").And.Contain("Draw N cards.");
        // The mixed rows of 2.3 are split: a card that prints X is on the X row, and a row with an N is on no X card.
        result.Rows.Where(r => r.Text.Contains("{X}", StringComparison.Ordinal)).Should().NotBeEmpty("a cost with {X} keeps it");
    }

    [Fact]
    public void AModeALevelBandAndAClassLevel_AreRowsOfTheirOwn_WithTheSectionShown()
    {
        RowNormaliser.WithSection("• Destroy target artifact.", new LineSection(SectionKind.Mode, "1")).Should().Be("[mode] Destroy target artifact.");
        RowNormaliser.WithSection("Flying", new LineSection(SectionKind.LevelBand, "4+")).Should().Be("[level N+] Flying");
        RowNormaliser.WithSection("Flying", new LineSection(SectionKind.LevelBand, "2-3")).Should().Be("[level N-N] Flying");
        RowNormaliser.WithSection("Draw a card.", new LineSection(SectionKind.ClassLevel, "2")).Should().Be("[class level N] Draw a card.");
        RowNormaliser.WithSection("Flying", LineSection.None).Should().Be("Flying");

        var rows = AbilityCatalog.Build().Rows.Select(r => r.Text).ToList();
        rows.Should().Contain("[mode] Counter target spell.").And.Contain("Counter target spell.")
            .And.Contain(r => r.StartsWith("[level N", StringComparison.Ordinal))
            .And.Contain(r => r.StartsWith("[class level N] ", StringComparison.Ordinal));
        // Coralhelm Commander's two "Flying" lines are not one row: one sits in a level band.
        rows.Should().Contain("Flying").And.Contain("[level N+] Flying");
    }

    [Fact]
    public void ACellOfAPartitionTheFamilyDoesNotDeclare_IsNotCounted()
    {
        var family = new AuditedFamily("fixture.split", new FamilyInfo { Rules = ["CR 702"], Partitions = ["flying", "reach"] }, null);
        ProofCell Cell(Scenario scenario, string partition) => new(family.Id, scenario, partition, null, "FakeProofTests.Test");

        AbilityCatalog.PassingCells(family,
            [Cell(Scenario.Baseline, "flying"), Cell(Scenario.Baseline, "reach"), Cell(Scenario.Copy, ""), Cell(Scenario.Copy, "pair:x:set")],
            _ => true).Should().Be(2);
    }

    [Fact]
    public void AFamilyWithoutItsSixScenarios_GivesRowsOnPerCardGames_NeverFamilyProved()
    {
        var result = AbilityCatalog.Build();
        var provable = FamilyRegistry.Audited.Where(f => f.Info.Form == ProofForm.Scenarios).SelectMany(f => new[] { f.Id, f.Id.StartsWith("line.", StringComparison.Ordinal) ? f.Id[5..] : f.Id }).ToHashSet();
        var perCard = FamilyRegistry.LineFamilies.Where(f => f.Info.Form == ProofForm.PerCardGames).Select(f => f.Name).ToHashSet();
        perCard.Should().NotBeEmpty();
        // "family proved" is a family in the six scenarios; the rows of a whole-line family on per-card games wait on them.
        result.Rows.Where(r => r.Status == AbilityCatalog.FamilyProved).Select(r => r.Family).Distinct().Should().OnlyContain(f => provable.Contains(f));
        result.Rows.Where(r => perCard.Contains(r.Family) && r.Status is AbilityCatalog.FamilyProved).Should().BeEmpty();
        result.Rows.Should().Contain(r => r.Status == AbilityCatalog.PerCardGames);
        var familiesWithPerCardRows = result.Families.Where(f => f.Status == AbilityCatalog.PerCardGames).ToArray();
        familiesWithPerCardRows.Where(f => f.PerCardForm != "definition-built").Should()
            .OnlyContain(f => f.PerCardForm == "per-card games" && f.Blocks.Length > 0);

        // A normalized keyword row can include part of a whole printed line proved by another family.
        // The row keeps its per-card evidence while the main family keeps its completed scenarios.
        var perCardCitations = perCard.Select(name => $"{CardRecords.FamilyProofPrefix}{name}(").ToArray();
        foreach (var family in familiesWithPerCardRows.Where(f => f.PerCardForm == "definition-built"))
        {
            provable.Should().Contain(family.Id);
            family.CellsPassing.Should().Be(family.CellsRequired);
            family.Blocks.Should().BeEmpty();
            foreach (var row in result.Rows.Where(r => r.Family == family.Id && r.Status == AbilityCatalog.PerCardGames))
            {
                var proofs = result.Index.Rows[row.Text]
                    .Where(occurrence => CardRecords.All.ContainsKey(occurrence.Card))
                    .SelectMany(occurrence => CardRecords.All[occurrence.Card].Lines.Where(line => line.Line == occurrence.Line))
                    .SelectMany(line => line.ProvedBy);
                proofs.Should().Contain(proof => perCardCitations.Any(prefix => proof.StartsWith(prefix, StringComparison.Ordinal)),
                    "the shared row {0} has a separate per-card citation", row.Text);
            }
        }
    }

    [Fact]
    public void TheFamiliesFile_HasTheNewColumns_AndTheNextFileIsOrderedByCardsUnlocked()
    {
        var result = AbilityCatalog.Build();
        AbilityCatalog.FamiliesHeader.Split('\t').Should().EndWith(
            ["kind", "readings", "cells", "exclusions", "per-card form", "blocks", "rules", "partitions", "reader", "games"]);
        AbilityCatalog.FormatFamilies(result).Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().OnlyContain(l => l.Split('\t').Length == 17);

        result.Next.Should().NotBeEmpty();
        result.Next.Select(u => u.Id).Should().OnlyHaveUniqueItems();
        result.Next.Select(u => (u.Unlocks, u.Share)).Should().BeInDescendingOrder();
        result.Next.Should().OnlyContain(u => u.Unlocks <= u.Cards, "a unit unlocks only cards it touches");
        // #5889: the cards refused only for a missing definition are a unit of their own.
        var definition = result.Next.Should().ContainSingle(u => u.Id == CatalogUnlocks.Definition).Which;
        definition.Text.Should().Be(CatalogUnlocks.DefinitionText);
        definition.Owner.Should().Be("#4625");
        AbilityCatalog.FormatNext(result).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Should().OnlyContain(l => l.Split('\t').Length == AbilityCatalog.NextHeader.Split('\t').Length);
        var ids = result.Next.Select(u => u.Id).ToHashSet();
        result.Pairs.Should().OnlyContain(p => ids.Contains(p.First) && ids.Contains(p.Second) && p.First != p.Second
            && p.Unlocks >= AbilityCatalog.PairsFrom);
        result.Pairs.Select(p => p.Unlocks).Should().BeInDescendingOrder();
        result.Next.Should().OnlyContain(u => u.Cards >= 1);
        // A unit that is not done, never a done row: no unit is a row that is done.
        var done = result.Rows.Where(r => r.Done).Select(r => "row:" + r.Id).ToHashSet();
        result.Next.Select(u => u.Id).Should().NotIntersectWith(done);
        AbilityCatalog.FormatNext(result).Split('\n')[1].Should().StartWith("1\t");
    }

    [Fact]
    public void TheSummary_HasTheMeasuresOfNineFour()
    {
        var summary = AbilityCatalog.Build().Summary.ToDictionary(m => m.Metric, StringComparer.Ordinal);
        var pool = AbilityCatalog.Pool().Count;
        summary[AbilityCatalog.CardsPlayable].Total.Should().Be(AbilityCatalog.Pool().Count(c => !c.IsAnotherPrinting),
            "cards playable is counted against every card of the pool, each once");
        foreach (var metric in new[] { "cards playable if checked", "cards wholly read", "rows on per-card games", "one-off nodes" })
            summary.Should().ContainKey(metric);
        summary["cards wholly read"].Total.Should().Be(pool);
        summary["one-off nodes"].Done.Should().BeLessThanOrEqualTo(summary["one-off nodes"].Total);
        // The new measures come after every old one, so that the history keeps its columns.
        AbilityCatalog.Build().Summary.Select(m => m.Metric).Skip(1).Take(1).Should().Equal(AbilityCatalog.CardsPlayable);
    }

    [Fact]
    public void TheInventoryOfARow_ListsItsCardsValuesAndWhatTheyAreBuiltFrom()
    {
        var result = AbilityCatalog.Build();
        var row = result.Rows.First(r => r.Text == "~ deals N damage to any target.");
        var text = AbilityCatalog.Inventory(result, [row.Id]);
        text.Should().Contain($"## row {row.Id}").And.Contain("distinct printed values").And.Contain("| card | line | section | record | built today | other lines |");
        foreach (var example in row.Examples.Split(" | ")) text.Should().Contain("| " + example + " |");
        text.Should().MatchRegex(@"\| (definition|json definition|factory|inline|template|binder|not at all) \|");
        AbilityCatalog.Inventory(result, ["nothere"]).Should().Contain("no row or node reading has this id");
    }

    /// <summary><c>tools/catalog.sh --inventory</c>: writes the inventory of the ids in the variable to the file in the other.</summary>
    [Fact]
    public void Inventory_IsWrittenWhenAsked()
    {
        var ids = Environment.GetEnvironmentVariable(AbilityCatalog.InventoryVariable);
        var path = Environment.GetEnvironmentVariable(AbilityCatalog.InventoryOutVariable);
        if (string.IsNullOrWhiteSpace(ids) || string.IsNullOrWhiteSpace(path)) return;
        File.WriteAllText(path, AbilityCatalog.Inventory(AbilityCatalog.Build(), ids.Split(' ', StringSplitOptions.RemoveEmptyEntries)));
    }
}
