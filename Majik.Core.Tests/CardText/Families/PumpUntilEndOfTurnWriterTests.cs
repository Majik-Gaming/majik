using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The generated frames for targeted entry pumps, mana-only team pumps, and limited self pumps
/// (CR 603.3d, 602.5b, 613.4c, 514.2).</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class PumpUntilEndOfTurnWriterTests
{
    private static readonly TargetSpec Creature = new(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), 1, 1, new())
        { Description = "target creature" };

    private static TriggeredAbilityDef Pump(int power, int toughness, Affected? who = null, DurationDef? duration = null, params TargetSpec[] targets) =>
        new(new TriggerDef.EntersSelf(), new EffectDef.ModifyPt(who ?? new Affected.Target(0), new QuantityDef.Fixed(power),
            new QuantityDef.Fixed(toughness), duration ?? DurationDef.UntilEndOfTurn), Seq.Of(targets.Length == 0 ? [TargetSpec.CreaturePermanent] : targets));

    [Fact]
    public void KinsbaileSkirmisher_KeepsItsExactCreatureTarget_SlotAndDuration_AndRegeneratesItsCommittedFile()
    {
        var row = Pool("Kinsbaile Skirmisher");
        var generated = Written(row);
        generated.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(
            new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.ModifyPt(new Affected.Target(0),
                new QuantityDef.Fixed(1), new QuantityDef.Fixed(1), DurationDef.UntilEndOfTurn), Seq.Of(Creature)));
        var committed = typeof(CardDefinition).Assembly.GetTypes().Single(t => DefinitionGenerator.CardOfGenerated(t) == row.Name);
        committed.GetProperty("Definition")!.GetValue(null).Should().Be(generated.Definition);

        var text = DefinitionSource.Write(generated);

        text.Should().NotContain(row.OracleText!).And.Contain("using Majik.Core.Layers;\nusing Majik.Core.Targeting;\n")
            .And.Contain("new EffectDef.ModifyPt(new Affected.Target(0), new QuantityDef.Fixed(1), new QuantityDef.Fixed(1), DurationDef.UntilEndOfTurn),\n"
                + "            Seq.Of(TargetSpec.CreaturePermanent)))");
    }

    [Fact]
    public void AZeroPump_IsWritten_AsItsOwnNumbers()
    {
        var text = DefinitionSource.Write(Hand(Pump(0, 2)));

        text.Should().Contain("new QuantityDef.Fixed(0), new QuantityDef.Fixed(2), DurationDef.UntilEndOfTurn)");
    }

    [Fact]
    public void ANegativePump_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Pump(-1, 1)));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AnotherDuration_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Pump(1, 1, duration: new DurationDef.Conditional([new DurationCondition(DurationObject.Source, DurationState.OnBattlefield)]))));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void AnotherSelector_HasNoWriter_TheTargetIsSlotZeroOnly()
    {
        var write = () => DefinitionSource.Write(Hand(Pump(1, 1, who: new Affected.Target(1))));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void ADifferentTarget_HasNoWriter()
    {
        var other = new TargetSpec(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)), 1, 1, new()) { Description = "target artifact" };

        var write = () => DefinitionSource.Write(Hand(Pump(1, 1, targets: other)));

        write.Should().Throw<NotSupportedException>();
    }

    [Theory]
    [InlineData("Plated Rootwalla", true)]
    [InlineData("Gerrard's Battle Cry", false)]
    public void ManaOnlyPump_RegeneratesTheCommittedDefinition(string name, bool limited)
    {
        var row = Pool(name);
        var generated = Written(row);
        var frame = generated.Definition.Faces[0].Abilities.Should().ContainSingle()
            .Which.Should().BeOfType<ActivatedAbilityDef>().Subject;
        frame.Targets.Should().BeEmpty();
        frame.Timing.OnceEachTurn.Should().Be(limited);
        var pump = frame.Effect.Should().BeOfType<EffectDef.ModifyPt>().Subject;
        pump.Duration.Should().Be(DurationDef.UntilEndOfTurn);
        pump.Who.GetType().Should().Be(limited ? typeof(Affected.ThisObject) : typeof(Affected.Each));
        var committed = typeof(CardDefinition).Assembly.GetTypes()
            .Single(t => DefinitionGenerator.CardOfGenerated(t) == name);
        committed.GetProperty("Definition")!.GetValue(null).Should().Be(generated.Definition);
        var text = DefinitionSource.Write(generated);
        text.Should().Contain("using Majik.Core.Layers;\n")
            .And.NotContain("using Majik.Core.Targeting;").And.NotContain(row.OracleText!);
        text.Should().Contain(limited ? "Affected.ThisObject.ThisCreature" : "EffectDef.ModifyPt.CreaturesYouControlUntilEndOfTurn");
        text.Contains("TimingDef.OncePerTurn", StringComparison.Ordinal).Should().Be(limited);
    }

    [Fact]
    public void AShortSelfReference_WritesTheCardNamePrefix()
    {
        var generated = Written(Pool("Wolfsbane, Highland Hero"));

        DefinitionSource.Write(generated).Should().Contain("new Affected.ThisObject(CardName[..9])");
    }

    [Theory]
    [InlineData("Plated Rootwalla", true)]
    [InlineData("Gerrard's Battle Cry", false)]
    public void AChangedActivationTiming_HasNoWriter(string name, bool limited)
    {
        var frame = (ActivatedAbilityDef)Written(Pool(name)).Definition.Faces[0].Abilities[0];
        var changed = new ActivatedAbilityDef(frame.Costs, frame.Targets, frame.Effect,
            limited ? TimingDef.AnyTime : TimingDef.OncePerTurn);

        var write = () => DefinitionSource.Write(Hand(changed));
        write.Should().Throw<NotSupportedException>();
    }
}
