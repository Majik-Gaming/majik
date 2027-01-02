using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class PyreswipeHawkWriterTests
{
    private const string Attack = "Whenever this creature attacks, " + ArtifactManaValueAttackPartition.EffectText + ".";
    private const string Expend = "Whenever you expend 6, gain control of up to one target artifact for as long as you control this creature.";
    private static readonly TriggeredLineFamily Family = new();
    private static readonly IAbilitySourceWriter Writer = Family;

    [Theory]
    [InlineData(Attack, ArtifactManaValueAttackPartition.Name)]
    [InlineData(Expend, ExpendArtifactControlPartition.Name)]
    public void EachPrintedLineOwnsItsTypedPartitionAndWritesOnlyThatFrame(string line, string partition)
    {
        var row = Row(line);
        var reading = Family.Read(row, line).Should().BeOfType<LineReading>().Which;
        reading.Parameters.Should().StartWith(partition + ";");
        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        var frame = Family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<TriggeredAbilityDef>().Which;
        frame.Optional.Should().BeFalse();
        if (partition == ExpendArtifactControlPartition.Name)
        {
            frame.When.Should().Be(new TriggerDef.Expend(6));
            var target = frame.Targets.Should().ContainSingle().Which;
            target.Filter.Should().Be(Selector.Permanents(ObjectFilter.Is(CardType.Artifact)));
            (target.Min, target.Max).Should().Be((0, 1));
            var duration = frame.Effect.Should().BeOfType<EffectDef.GainControl>().Which.Duration;
            duration.Should().BeOfType<DurationDef.Conditional>().Which.Conditions.Should().Equal(new DurationCondition(DurationObject.Source, DurationState.ControlledByYou));
        }
        else
        {
            frame.Targets.Should().BeEmpty();
            frame.When.Should().Be(new TriggerDef.AttacksSelf("this creature"));
            var pump = frame.Effect.Should().BeOfType<EffectDef.ModifyPt>().Which;
            pump.Power.Should().Be(new QuantityDef.InView(Quantity.GreatestManaValue(
                Selector.Permanents(ObjectFilter.Is(CardType.Artifact) & ObjectFilter.YouControl))));
            pump.Toughness.Should().Be(QuantityDef.Of(0));
        }
        Writer.TryWriteAbility(frame, row.Name).Should().NotBeNull();
        Writer.TryWriteAbility(frame with { FunctionsIn = ZoneType.Graveyard }, row.Name).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeTrue();
    }

    [Fact]
    public void AnAttackCanAddTheGreatestArtifactManaValueToBothStats()
    {
        var line = Attack.Replace("+X/+0", "+X/+X", StringComparison.Ordinal);
        var row = Row(line);
        var reading = Family.Read(row, line).Should().BeOfType<LineReading>().Which;
        var frame = TriggeredLineFamily.Frame(reading)!;
        frame.When.Should().Be(new TriggerDef.AttacksSelf("this creature"));
        var binding = frame.Effect.Should().BeOfType<EffectDef.WhereX>().Which;
        binding.Amount.Should().Be(new QuantityDef.InView(Quantity.GreatestManaValue(
            Selector.Permanents(ObjectFilter.Is(CardType.Artifact) & ObjectFilter.YouControl))));
        var pump = binding.Then.Should().BeOfType<EffectDef.ModifyPt>().Which;
        pump.Power.Should().Be(QuantityDef.AnnouncedX);
        pump.Toughness.Should().Be(QuantityDef.AnnouncedX);
        Family.TryRender(reading).Should().Be(line);
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeTrue();
    }

    [Theory]
    [InlineData(Attack, "greatest mana value", "total mana value")]
    [InlineData(Attack, "artifacts you control", "artifacts an opponent controls")]
    [InlineData(Attack, "this creature attacks", "this creature enters")]
    [InlineData(Expend, "up to one target artifact", "target artifact")]
    [InlineData(Expend, "target artifact", "target creature")]
    [InlineData(Expend, "you control this creature", "this creature remains on the battlefield")]
    [InlineData(Expend, "you control this creature", "you control Grizzly Bears")]
    public void OtherAmountsTargetsEventsAndDurationsStayUnproved(string printed, string term, string changed)
    {
        var line = printed.Replace(term, changed, StringComparison.Ordinal);
        var row = Row(line);
        Grammar.Engine.ReadAbilitySyntax<TriggeredAbilityDef>(line, row, out _).Should().BeNull();
        Family.Read(row, line).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeFalse();
    }

    [Theory]
    [InlineData(Attack)]
    [InlineData(Expend)]
    public void AQuotedOrStationGrantedOccurrenceCannotAcquireTheOrdinaryProof(string line)
    {
        foreach (var row in new[] { Row("Equipped creature has “Flying\n" + line + "\nTrample.”"), Row("Station\n10+ | " + line) })
        {
            Family.Read(row, line).Should().BeNull();
            OracleTriggeredAbilityBinder.InstallsFrame(row, line).Should().BeFalse();
        }
    }

    private static CardEntity Row(string oracle) => new() { Name = "Fixture", TypeLine = "Creature", OracleText = oracle };
}
