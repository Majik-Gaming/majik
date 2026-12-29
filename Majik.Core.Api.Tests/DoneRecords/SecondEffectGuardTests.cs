using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class SecondEffectGuardTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    public void TheCitedOperationsHaveTheirRequiredSecondEffectGames()
    {
        var filter = CardFilter.Current;
        var declarations = SecondEffectEvidence.Declared;
        var required = SecondEffectEvidence.Required;
        IReadOnlySet<string>? names = null;
        if (filter.IsActive)
        {
            var keys = declarations.Where(game => filter.Lists(game.Card) || game.Helpers.Any(filter.Lists))
                .Select(game => game.Key).ToHashSet();
            declarations = declarations.Where(game => keys.Contains(game.Key)).ToArray();
            required = required.Where(keys.Contains).ToArray();
            names = filter.Names.Concat(declarations.Select(game => game.Card)).ToHashSet(StringComparer.Ordinal);
        }
        using var allTheoryRows = CardFilter.EveryCard();
        var slots = SecondEffectReads.Catalog(names);
        var evidence = SecondEffectEvidence.Discover(declarations);
        var check = SecondEffectEvidence.Check(slots, evidence, required,
            SecondEffectEvidence.IsPlayableArrangement);
        var missing = check.Missing(slots);
        var report = check.Report(slots, missing).ToArray();
        foreach (var line in report) output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("MAJIK_CATALOG_EVIDENCE") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            File.WriteAllLines(Path.Combine(folder, "second-effects.md"), report);
            File.WriteAllLines(Path.Combine(folder, "second-effects.tsv"),
                new[] { "playable cards\treader\trole\tproperty\ttime\tfirst card\tline\tface\tsection\tslot" }
                    .Concat(missing.Select(gap => $"{gap.Cards}\t{gap.Key.Reader}\t{gap.Key.Role}\t{gap.Key.Property}\t{gap.Key.Time}\t"
                        + $"{gap.First.Card}\t{gap.First.Line}\t{gap.First.Face}\t{gap.First.Section}\t{gap.First.Path}")));
        }
        check.Errors.Should().BeEmpty();
        SecondEffectEvidence.Required.Should().NotBeEmpty("the declarations are found by reflection");
        SecondEffectEvidence.Undeclared(SecondEffectEvidence.Declared).Should().BeEmpty();
    }

    [Fact]
    public void ReadRegistryRejectsDuplicateAndStaleDeclarations()
    {
        var read = SecondEffectReadRegistry.All[typeof(CostDef.DiscardSelf)];
        var duplicate = Assert.Throws<InvalidOperationException>(() =>
            SecondEffectReadRegistry.BuildIndex([read, read], typeof(CostDef).Assembly));
        duplicate.Message.Should().Contain(typeof(CostDef.DiscardSelf).FullName).And.Contain("two second-effect readers");

        var stale = Assert.Throws<InvalidOperationException>(() =>
            SecondEffectReadRegistry.BuildIndex([read], typeof(SecondEffectGuardTests).Assembly));
        stale.Message.Should().Contain(read.GetType().Name).And.Contain("is not a concrete engine type");
    }

    // A file is read ahead of the switch, so a record in both would leave its case there doing nothing.
    [Fact]
    public void NoRecordIsReadByBothTheSwitchAndAFile()
    {
        var source = File.ReadAllText(Path.Combine(Ratchet.RepoRoot(),
            "Majik.Core.Api.Tests", "Families", "SecondEffects", "SecondEffectReads.cs"));

        SecondEffectReadRegistry.All.Keys.Select(Written)
            .Where(name => Regex.IsMatch(source, $@"(?<![\w.]){Regex.Escape(name)}(?![\w.])"))
            .Should().BeEmpty("a record is read by its file or by the switch, not both");
        Regex.IsMatch(source, $@"(?<![\w.]){Regex.Escape(Written(typeof(CostDef.Mana)))}(?![\w.])")
            .Should().BeTrue("the check reads the switch");

        static string Written(Type type) =>
            type.DeclaringType is { } outer ? Written(outer) + "." + type.Name : type.Name;
    }

    // The walk gives a file what a case of the switch has, its family's case included (CostDef here).
    [Fact]
    public void AReaderFileIsReadAheadOfTheSwitchWithItsHelpers()
    {
        var line = new LineSlot("Fixture", 1, 0, default, "", "spell");
        SecondEffectReads.Walk(new CostDef.DiscardSelf(), line, "fixture", true).Should().ContainSingle()
            .Which.Key.Should().Be(new ReadKey("fixture", "source/discard", "zone identity", ReadTime.Pay));

        var filter = ObjectFilter.Is(CardType.Creature);
        var slots = new List<ReadSlot>();
        var walked = new List<(string Path, string Role, ReadTime Time)>();
        var read = new ReadContext(slots, line, "fixture", true, filter, "root", "operand", ReadTime.Resolve, null,
            (_, path, role, time, _) => walked.Add((path, role, time)));

        read.AddCharacteristics(filter).Should().Be(ReadFlow.Children);
        slots.Should().BeEquivalentTo(SecondEffectReads.Walk(filter, line, "fixture", true));
        read.Definition.Should().Be("root");
        read.Visit(filter, "Inner", "target", ReadTime.Offer);
        walked.Should().Equal(("spell.Inner", "target", ReadTime.Offer));

        slots.Clear();
        read.AddChosenFace().Should().BeFalse();
        read.EnterCost();
        (read.Role, read.Time).Should().Be(("resource/HasCardType", ReadTime.Pay));
        read.Role = "spell/cost filter";
        read.AddChosenFace().Should().BeTrue();
        read.Exclude("CR 107.1");
        read.Uncovered("operand/other");
        slots.Select(slot => (slot.Key.Property, slot.Exclusion)).Should().Equal(
            ("chosen face", null), ("none", "CR 107.1"), ("uncovered", null));
    }

    [Fact]
    public void NestedReadsKeepTheirRoleTimeAndSlot()
    {
        var filter = ObjectFilter.Is(CardType.Creature);
        var target = new TargetSpec(Selector.Permanents(filter), 1, 1, TargetRules.None);
        var spell = new SpellDef(Seq.Of(target), new EffectDef.Draw(new QuantityDef.CountOf(
            new Affected.Each(Selector.Permanents(new ObjectFilter.Not(filter))))));
        var line = new LineSlot("Fixture", 2, 1, default, "family:fixture(read)", "spell");

        var slots = SecondEffectReads.Walk(spell, line, "fixture", true);
        slots.Where(slot => slot.Key.Property == "Types").Select(slot => (slot.Key.Role, slot.Key.Time))
            .Should().BeEquivalentTo(new[]
            {
                ("target/HasCardType", ReadTime.Offer), ("target/HasCardType", ReadTime.Resolve),
                ("operand/count/negated/HasCardType", ReadTime.Resolve),
            });
        slots.Should().OnlyContain(slot => slot.Line.Face == 1 && slot.Line.Line == 2 && slot.Line.Citation == line.Citation);
        slots.Should().Contain(slot => slot.Line.Path == "spell.Effect.Count.Group.Filter.Filter.A");
    }

    [Fact]
    public void OpaqueSelectorsAreUncoveredAndOffZoneReadsNameTheirRule()
    {
        var line = new LineSlot("Fixture", 1, 0, default, "", "spell");
        var opaque = SecondEffectReads.Walk(Selector.Described("target creature"), line, "fixture", true);
        opaque.Should().ContainSingle().Which.Should().Match<ReadSlot>(slot => slot.Exclusion == null && slot.Key.Property == "uncovered");
        var offZone = SecondEffectReads.Walk(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.Any), line, "fixture", true);
        offZone.Should().ContainSingle().Which.Exclusion.Should().Contain("CR 109.2");
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("skipped")]
    [InlineData("empty")]
    [InlineData("wrong role")]
    [InlineData("stale")]
    [InlineData("no helper")]
    [InlineData("tag")]
    public void BrokenEvidenceFails(string change)
    {
        var filter = ObjectFilter.Is(CardType.Creature);
        var slot = new ReadSlot(new LineSlot("Fixture", 1, 0, default, "family:fixture(read)", "spell.effect"),
            new ReadKey("fixture", "operand/filter", "copy", ReadTime.Resolve), filter, true);
        var witness = new CaseEvidence(slot.Key, slot.Line, filter, "Example.Game", ["Helper"], 2, true, true);
        CaseEvidence[] cases = change switch
        {
            "missing" => [],
            "duplicate" => [witness, witness],
            "skipped" => [witness with { Runs = false }],
            "empty" => [witness with { HasRow = false }],
            "wrong role" => [witness with { Key = witness.Key with { Role = "source/filter" } }],
            "stale" => [witness with { Node = ObjectFilter.Is(CardType.Artifact) }],
            "no helper" => [witness with { Helpers = [] }],
            "tag" => [witness with { Tagged = false }],
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

        SecondEffectEvidence.Check([slot], [witness], [slot.Key], _ => true).Errors.Should().BeEmpty();
        SecondEffectEvidence.Check([slot], cases, [slot.Key], _ => true).Errors
            .Should().Contain(error => error.Contains(change, StringComparison.Ordinal))
            .And.Contain(error => error.Contains($"{slot.Key.Reader} {slot.Key}", StringComparison.Ordinal));
    }

    // CR 608.2h, 707.10, 709.4: what a second effect can change is never excluded with the values that cannot.
    [Fact]
    public void FixedValuesDoNotExcludeTheOperationOrAReadThatCanChange()
    {
        var line = new LineSlot("Fixture", 1, 0, default, "", "spell");

        var discover = SecondEffectReads.Walk(new EffectDef.Discover(new QuantityDef.Fixed(4)), line, "fixture", true);
        discover.Should().Contain(slot => slot.Exclusion == null && slot.Key.Property == "uncovered"
            && slot.Key.Role == "operand/Discover");

        var announced = SecondEffectReads.Walk(new EffectDef.Draw(new QuantityDef.X()), line, "fixture", true);
        announced.Should().ContainSingle().Which.Key.Property.Should().Be("copy");

        var graveyard = SecondEffectReads.Walk(
            Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.Is(CardType.Creature)), line, "fixture", true);
        graveyard.Should().Contain(slot => slot.Exclusion == null && slot.Key.Property == "other faces");
    }

    [Fact]
    public void AGapIsReportedUntilItsKeyIsRequired()
    {
        var line = new LineSlot("Fixture", 1, 0, default, "family:fixture(read)", "spell.effect");
        var filter = ObjectFilter.Is(CardType.Creature);
        var slots = SecondEffectReads.Walk(filter, line, "fixture", true);
        var copy = slots.Single(slot => slot.Key.Property == "copy");
        var type = slots.Single(slot => slot.Key.Property == "Types");
        var witness = new CaseEvidence(copy.Key, line, filter, "Example.Game", ["Helper"], 2, true, true);

        var reportOnly = SecondEffectEvidence.Check(slots, [witness], [copy.Key], _ => true);
        reportOnly.Errors.Should().BeEmpty();
        reportOnly.Missing(slots).Should().ContainSingle().Which.Key.Should().Be(type.Key);

        var enforced = SecondEffectEvidence.Check(slots, [witness], [copy.Key, type.Key], _ => true);
        enforced.Errors.Should().ContainSingle().Which.Should().Contain($"{type.Key}: missing second-effect game");
    }
}
