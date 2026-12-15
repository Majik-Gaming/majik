using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6120 — the writer of "When this creature enters, put a +1/+1 counter on target creature." and its two- and
/// three-counter wordings (CR 603.3d, 608.2b, 122.1a): the whole frame, the kind, the number, the target and its slot.</summary>
[Trait("NotAGuard", "unit tests of one family's writer, the command over a folder of its own")]
public sealed class PutCountersOnTargetWriterTests
{
    private static TriggeredAbilityDef Put(int count, TriggerDef? when = null, Affected? who = null, CounterType? kind = null,
        params TargetSpec[] targets) =>
        new(when ?? new TriggerDef.EntersSelf(), new EffectDef.PutCounters(who ?? new Affected.Target(0), kind ?? CounterType.PlusOnePlusOne, count),
            Seq.Of(targets.Length == 0 ? [TargetSpec.CreaturePermanent] : targets));

    [Theory]
    [InlineData("a", 1)]
    [InlineData("two", 2)]
    [InlineData("three", 3)]
    public void TheFrame_IsWrittenAsItsOwnCall_WithNoTextOfTheCard(string number, int count)
    {
        var noun = count == 1 ? "counter" : "counters";
        var row = Row("Zz Fixture Counter", text: $"When this creature enters, put {number} +1/+1 {noun} on target creature.");

        var text = FileOf(row);

        text.Should().Contain("using Majik.Core.Counters;\nusing Majik.Core.Definitions;\nusing Majik.Core.Targeting;\n")
            .And.Contain("new TriggeredAbilityDef(new TriggerDef.EntersSelf(),\n"
                + $"            new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, {count}),\n"
                + "            Seq.Of(TargetSpec.CreaturePermanent)))")
            .And.NotContain("When this creature enters");
        Written(row).Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(Put(count));
    }

    [Fact]
    public void BondBeetle_RegeneratesItsCommittedFile_AndTheDefinitionIsTheFrame()
    {
        var row = Pool("Bond Beetle");
        var generated = Written(row);
        generated.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(Put(1));
        var committed = typeof(CardDefinition).Assembly.GetTypes().Single(t => DefinitionGenerator.CardOfGenerated(t) == row.Name);
        committed.GetProperty("Definition")!.GetValue(null).Should().Be(generated.Definition);
        DefinitionSource.Write(generated).Should().NotContain(row.OracleText!);
    }

    [Fact]
    public void ALegendaryCardsOwnShortName_IsAReference_AndTheFileHasNoName()
    {
        var row = Row("Zz Fixture, The Counter", typeLine: "Legendary Creature — Bird",
            text: "When Zz Fixture enters, put a +1/+1 counter on target creature.");

        FileOf(row).Should().Contain("new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 1)")
            .And.NotContain("When Zz Fixture");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public void ANumberTheFamilyDoesNotRead_HasNoWriter(int count)
    {
        var write = () => DefinitionSource.Write(Hand(Put(count)));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    [Fact]
    public void AnotherKind_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Put(1, kind: CounterType.MinusOneMinusOne)));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AnotherTrigger_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Put(1, when: new TriggerDef.DiesSelf())));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AnotherEffect_HasNoWriter()
    {
        var other = new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Regenerate(new Affected.ThisObject()));

        var write = () => DefinitionSource.Write(Hand(other));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AnotherSlot_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Put(1, who: new Affected.Target(1))));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void ADistributiveTarget_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Put(1, who: new Affected.Target(0, Distributive: true))));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AnExtraTarget_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Put(1, targets: [TargetSpec.CreaturePermanent, TargetSpec.CreaturePermanent])));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void ADifferentTarget_HasNoWriter()
    {
        var artifact = new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), 1, 1, new()) { Description = "target artifact" };

        var write = () => DefinitionSource.Write(Hand(Put(1, targets: artifact)));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AnOptionalTarget_HasNoWriter()
    {
        var upToOne = new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 0, 1, new()) { Description = "up to one target creature" };

        var write = () => DefinitionSource.Write(Hand(Put(1, targets: upToOne)));

        write.Should().Throw<NotSupportedException>();
    }

    // The frame's own reading and the pool's lines: the whole line is the family's, or no family's.
    [Theory]
    [InlineData("When this creature enters, put a +1/+1 counter on target creature. You gain 1 life.")]
    [InlineData("When this creature enters, put a +1/+1 counter on up to one target creature.")]
    [InlineData("When this creature enters, put a +1/+1 counter on another target creature.")]
    [InlineData("When this creature enters, put a +1/+1 counter on target creature you control.")]
    [InlineData("When this creature enters, put a -1/-1 counter on target creature.")]
    [InlineData("When this creature enters, put X +1/+1 counters on target creature.")]
    [InlineData("When this creature enters, put six +1/+1 counters on target creature.")]
    [InlineData("When this creature enters, put a +1/+1 counters on target creature.")]
    [InlineData("When this creature enters, put two +1/+1 counter on target creature.")]
    [InlineData("When this creature enters, put a shield counter on target creature.")]
    [InlineData("When this creature enters the battlefield, put a +1/+1 counter on target creature.")]
    [InlineData("Whenever another creature enters, put a +1/+1 counter on target creature.")]
    public void ALineOfAnotherShape_IsRefused(string line)
    {
        var refused = Refused(Row("Zz Fixture Counter", text: line));

        refused.Should().ContainSingle().Which.Should().Contain("line 1 is not read whole by any family");
    }

    [Fact]
    public void ANoncreatureSource_IsRefused()
    {
        var row = Row("Zz Fixture Aura", typeLine: "Enchantment — Aura", cost: "{1}{G}", power: null, toughness: null,
            text: "Enchant creature\nWhen this Aura enters, put a +1/+1 counter on target creature.");

        Refused(row).Should().NotBeEmpty();
    }

    [Fact]
    public void ALevelSection_IsRefused()
    {
        var row = Row("Zz Fixture Leveler", text: "Level up {1}\nLEVEL 1-2\n1/1\nWhen this creature enters, put a +1/+1 counter on target creature.");

        Refused(row).Should().NotBeEmpty();
    }
}
