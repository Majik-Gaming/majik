using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6120 — the writer of "When this creature enters, put a +1/+1 counter on target creature." and its two- and
/// three-counter wordings (CR 603.3d, 608.2b, 122.1a): the whole frame, the kind, the number, the target and its slot.</summary>
[Trait("NotAGuard", "unit tests of one family's writer, the command over a folder of its own")]
public sealed class PutCountersOnTargetWriterTests
{
    [Theory]
    [InlineData("Flying")]
    [InlineData("When this creature enters, put a +1/+1 counter on it.")]
    [InlineData("When this creature blocks, put a +1/+1 counter on target creature.")]
    public void TheBinderRejectsUnrelatedTextWithoutAllocating(string text)
    {
        var accepted = false;
        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++) accepted |= PutCountersOnTargetFamily.MayRead(text);
        }).AtMost(0);
        accepted.Should().BeFalse();
    }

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
        NamedCardFactory.RequireDefinition(row.Name).Should().Be(generated.Definition);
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
        var write = () => DefinitionSource.Write(Hand(Put(1, kind: CounterType.Charge)));

        write.Should().Throw<NotSupportedException>();
    }

    // #6296 — a trigger that is not the creature's own is the triggered frame's to write, and exactly one writer takes it.
    [Fact]
    public void AnotherTrigger_IsWrittenAsTheTriggeredFrame()
    {
        var source = DefinitionSource.Write(Hand(Put(1, when: TriggerDef.ObjectEnters.Landfall)));

        source.Should().Contain("TriggerDef.ObjectEnters.Landfall");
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

    [Theory]
    [InlineData("target artifact", "CardType.Artifact", "1, 1")]
    [InlineData("up to one target creature", "CardType.Creature", "0, 1")]
    [InlineData("each of up to two other target creatures you control", "ObjectFilter.YouControl", "0, 2")]
    public void FilteredEntryWritesTheTypedTarget(string target, string filter, string count)
    {
        var line = $"When this creature enters, put a -1/-1 counter on {target}.";
        FileOf(Row("Zz Fixture Counter", text: line)).Should().Contain("CounterType.MinusOneMinusOne")
            .And.Contain(filter).And.Contain(count).And.NotContain(line);
    }

    // #6120, part 3 — each trigger the family reads is a call of its own: the trigger record, the counter's name and the target.
    [Theory]
    [InlineData("When this creature dies, put a +1/+1 counter on target creature.", "DiesSelf", "CounterType.PlusOnePlusOne")]
    [InlineData("Whenever this creature attacks, put a -1/-1 counter on target creature.", "AttacksSelf", "CounterType.MinusOneMinusOne")]
    [InlineData("When this creature enters or dies, put a +1/+1 counter on target creature.", "EntersOrDiesSelf", "CounterType.PlusOnePlusOne")]
    [InlineData("Whenever this creature enters or attacks, put a double strike counter on target creature.", "EntersOrAttacksSelf", "CounterType.DoubleStrike")]
    [InlineData("When this creature dies, put an indestructible counter on target creature.", "DiesSelf", "CounterType.Indestructible")]
    [InlineData("Whenever this creature attacks, put two first strike counters on target creature.", "AttacksSelf", "CounterType.FirstStrike")]
    [InlineData("When this creature attacks, put a +1/+1 counter on target creature.", "AttacksSelf", "CounterType.PlusOnePlusOne")]
    public void EachTrigger_IsWrittenWithItsOwnRecordAndTheCountersName(string line, string trigger, string counter)
    {
        var row = Row("Zz Fixture Counter", text: line);

        FileOf(row).Should().Contain($"new TriggerDef.{trigger}(").And.Contain(counter).And.NotContain(line);
        Written(row).Definition.Faces[0].Abilities.Should().ContainSingle();
    }

    [Theory]
    [InlineData("Whenever this creature attacks, put a flying counter on target creature and you gain 1 life.")]
    [InlineData("When this creature dies or attacks, put a +1/+1 counter on target creature.")]
    [InlineData("When this creature attacks, put a +1/+1 counter on target creature unless it has flying.")]
    [InlineData("Whenever this creature dies, put a +1/+1 counter on target creature.")]
    [InlineData("When this creature dies, put a decayed counter on target creature.")]
    [InlineData("When this creature dies, put a flying counters on target creature.")]
    [InlineData("When this creature dies, put a Flying counter on target creature.")]
    public void ATriggerLineOfAnotherShape_IsRefused(string line)
    {
        var refused = Refused(Row("Zz Fixture Counter", text: line));

        refused.Should().ContainSingle().Which.Should().Contain("line 1 is not read whole by any family");
    }

    [Fact]
    public void AttackOrBlockCountersAreWrittenByTheSharedTriggerFamily()
    {
        const string line = "Whenever this creature attacks or blocks, put a +1/+1 counter on target creature.";
        var row = Row("Zz Fixture Counter", text: line);

        Assert.Null(new PutCountersOnTargetFamily().Read(row, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Written(row).Definition.Faces[0].Abilities));
        Assert.IsType<TriggerDef.AttacksOrBlocksSelf>(frame.When);
        Assert.Equal(new EffectDef.PutCounters(new Affected.Target(0), CounterType.PlusOnePlusOne, 1), frame.Effect);
        Assert.Equal(TargetSpec.CreaturePermanent, Assert.Single(frame.Targets));
    }

    [Theory]
    [InlineData("target creature you control", "ObjectFilter.YouControl")]
    [InlineData("another target attacking creature", "ObjectFilter.Attacking")]
    [InlineData("another target tapped creature you control", "ObjectFilter.Tapped")]
    [InlineData("target creature you control with power 2 or less", "ObjectFilter.PowerAtMost(2)")]
    [InlineData("target creature with power 3 or greater", "ObjectFilter.PowerAtLeast(3)")]
    public void ATriggerTargetsItsFilters_AreWrittenAsTypedData(string target, string filter)
    {
        var line = $"When this creature dies, put a +1/+1 counter on {target}.";

        FileOf(Row("Zz Fixture Counter", text: line)).Should().Contain(filter).And.NotContain(line);
    }

    // The frame's own reading and the pool's lines: the whole line is the family's, or no family's.
    [Theory]
    [InlineData("When this creature enters, put a +1/+1 counter on target creature. You may gain 1 life.")]
    [InlineData("When this creature enters, put X +1/+1 counters on target creature.")]
    [InlineData("When this creature enters, put six +1/+1 counters on target creature.")]
    [InlineData("When this creature enters, put a +1/+1 counters on target creature.")]
    [InlineData("When this creature enters, put two +1/+1 counter on target creature.")]
    [InlineData("When this creature enters, put a scream counter on target creature.")]
    [InlineData("When this creature enters the battlefield, put a +1/+1 counter on target creature.")]
    public void ALineOfAnotherShape_IsRefused(string line)
    {
        var refused = Refused(Row("Zz Fixture Counter", text: line));

        refused.Should().ContainSingle().Which.Should().Contain("line 1 is not read whole by any family");
    }

    // "An opponent controls" is the triggered frame's to prove, wherever the words stand in the target phrase. No game of
    // the frame puts counters on a death, so that pair is nobody's (#352971238): the type alone is not a proof.
    [Theory]
    [InlineData("target creature an opponent controls")]
    [InlineData("target creature an opponent controls with power 3 or less")]
    [InlineData("target creature an opponent controls with flying")]
    [InlineData("up to one target creature an opponent controls")]
    public void AnOpponentsTarget_IsNotTheCountersFamilys_AndTheTriggeredFrameReadsIt(string target)
    {
        foreach (var trigger in new[] { "When this creature enters", "Whenever this creature attacks" })
        {
            var line = $"{trigger}, put a -1/-1 counter on {target}.";
            var row = Row("Zz Fixture Counter", text: line);

            new PutCountersOnTargetFamily().Read(row, line).Should().BeNull(line);
            new TriggeredLineFamily().Read(row, line).Should().NotBeNull(line);
        }

        var dies = $"When this creature dies, put a -1/-1 counter on {target}.";
        new TriggeredLineFamily().Read(Row("Zz Fixture Counter", text: dies), dies).Should().BeNull(dies);
    }

    [Fact]
    public void ANoncreatureSource_IsNotTheCountersFamilys_AndTheTriggeredFrameReadsIt()
    {
        const string line = "When this Aura enters, put a +1/+1 counter on target creature.";
        var row = Row("Zz Fixture Aura", typeLine: "Enchantment — Aura", cost: "{1}{G}", power: null, toughness: null,
            text: "Enchant creature\n" + line);

        new PutCountersOnTargetFamily().Read(row, line).Should().BeNull();
        new TriggeredLineFamily().Read(row, line).Should().NotBeNull();
    }

    [Fact]
    public void ALevelSection_IsRefused()
    {
        var row = Row("Zz Fixture Leveler", text: "Level up {1}\nLEVEL 1-2\n1/1\nWhen this creature enters, put a +1/+1 counter on target creature.");

        Refused(row).Should().NotBeEmpty();
    }
}
