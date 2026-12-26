using FluentAssertions;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.DoneRecords;

[Trait("Category", "Guard")]
public sealed class SecondEffectGuardTests(ITestOutputHelper output)
{
    [Fact]
    public void TheCitedOperationsHaveTheirRequiredSecondEffectGames()
    {
        var slots = SecondEffectReads.Catalog();
        var evidence = SecondEffectEvidence.Discover(SecondEffectEvidence.Declared);
        var check = SecondEffectEvidence.Check(slots, evidence, SecondEffectEvidence.Required,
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
        var read = SecondEffectReadRegistry.All[typeof(QuantityDef.X)];
        var duplicate = Assert.Throws<InvalidOperationException>(() =>
            SecondEffectReadRegistry.BuildIndex([read, read], typeof(QuantityDef).Assembly));
        duplicate.Message.Should().Contain(typeof(QuantityDef.X).FullName).And.Contain("two second-effect readers");

        var stale = Assert.Throws<InvalidOperationException>(() =>
            SecondEffectReadRegistry.BuildIndex([read], typeof(SecondEffectGuardTests).Assembly));
        stale.Message.Should().Contain(read.GetType().Name).And.Contain("is not a concrete engine type");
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
