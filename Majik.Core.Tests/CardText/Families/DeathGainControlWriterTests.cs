using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class DeathGainControlWriterTests
{
    private const string Keiga = "Keiga, the Tide Star";
    private const string Line = "When Keiga dies, gain control of target creature.";
    private static readonly TriggeredLineFamily Family = new();
    private static readonly IAbilitySourceWriter Writer = Family;

    [Fact]
    public void ThePrintedOccurrenceHasADeathFrameAndOneMandatoryCreatureTarget()
    {
        var row = Row(Line);
        var reading = Family.Read(row, Line).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().StartWith(DeathGainControlPartition.Name + ";");
        Family.TryRender(reading).Should().Be(Line);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        var frame = Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.When.Should().Be(new TriggerDef.DiesSelf("Keiga"));
        frame.Targets.Should().Equal(TargetSpec.CreaturePermanent);
        frame.Effect.Should().Be(new EffectDef.GainControl(0));
        Writer.TryWriteAbility(frame, Keiga).Should().NotBeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, Line).Should().BeTrue();
    }

    [Fact]
    public void EntryGainsControlThroughTheWatchedEventProduct()
    {
        const string line = "When Keiga enters, gain control of target creature.";
        var row = Row(line);
        var reading = Family.Read(row, line).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().StartWith(WatchedEventPartition.Name + ";");
        Family.TryRender(reading).Should().Be(line);
        var frame = Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.When.Should().Be(new TriggerDef.EntersSelf("Keiga"));
        frame.Targets.Should().Equal(TargetSpec.CreaturePermanent);
        frame.Effect.Should().Be(new EffectDef.GainControl(0));
        Writer.TryWriteAbility(frame, Keiga).Should().NotBeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeTrue();
    }

    [Theory]
    [InlineData("When Keiga dies, you may gain control of target creature.")]
    [InlineData("When Keiga dies, gain control of up to one target creature.")]
    [InlineData("When Keiga dies, gain control of target artifact.")]
    [InlineData("When Keiga dies, gain control of target creature until end of turn.")]
    [InlineData("When Keiga dies, gain control of target creature for as long as you control this creature.")]
    public void OtherTriggerPaymentTargetAndDurationShapesStayUnclaimed(string line)
    {
        var row = Row(line);
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, row, out _).Should().BeNull();
        Family.Read(row, line).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeFalse();
    }

    [Fact]
    public void ScopedOccurrenceDoesNotReachAQuotedOrStationGrantedDeathTrigger()
    {
        var quoted = Row("Equipped creature has “Flying\n" + Line + "\nTrample.”");
        Family.Read(quoted, Line).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(quoted, Line).Should().BeFalse();
        var station = Row("Station\n10+ | " + Line);
        Family.Read(station, Line).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(station, Line).Should().BeFalse();
    }

    [Fact]
    public void ThePartitionReservesTypedVariantsThatHaveNoProof()
    {
        var frame = new TriggeredAbilityDef(new TriggerDef.DiesSelf("Keiga"), new EffectDef.GainControl(0),
            Seq.Of(TargetSpec.CreaturePermanent));
        TriggeredAbilityDef[] variants =
        [
            frame with { Optional = true },
            frame with { FunctionsIn = ZoneType.Graveyard },
            new(frame.When, new EffectDef.GainControl(1), frame.Targets),
        ];
        foreach (var variant in variants)
        {
            TriggeredLinePartition.OwnerOf(variant).Should().BeOfType<DeathGainControlPartition>();
            Writer.TryWriteAbility(variant, Keiga).Should().BeNull();
        }
    }

    private static CardEntity Row(string oracle) =>
        new() { Name = Keiga, TypeLine = "Legendary Creature — Dragon Spirit", OracleText = oracle };
}
