using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class JoinedSourcePowerReaderTests
{
    private const string Cast = "Whenever you cast an instant or sorcery spell";
    private const string Third = "Whenever you cast your third spell each turn";
    private const string Damage = "deals damage equal to its power to any target";
    private const string Counter = "put a +1/+1 counter on ";
    private static readonly TriggeredLineFamily Family = new();

    [Theory]
    [InlineData(Cast + ", " + Counter + "this creature. Then this creature " + Damage + ".",
        "this creature", EffectDef.StepJoin.SentenceThen)]
    [InlineData(Third + ", " + Counter + "Fixture Dragon, then it " + Damage + ".",
        "it", EffectDef.StepJoin.CommaThen)]
    public void WritesTheTwoStepsWithOneTargetInTheirPrintedOrder(string line, string printedSource, EffectDef.StepJoin join)
    {
        var row = Row(line);
        var reading = Assert.IsType<LineReading>(Family.Read(row, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        var instructions = Assert.IsType<EffectDef.Instructions>(frame.Effect);
        Assert.IsType<EffectDef.PutCounters>(instructions.Steps[0]);
        var damage = Assert.IsType<EffectDef.DealDamage>(instructions.Steps[1]);
        Assert.Equal(new QuantityDef.SourcePower("its"), damage.Amount);
        Assert.Equal(printedSource, damage.PrintedSource);
        Assert.Null(damage.Dealer);
        Assert.Equal(join, Assert.Single(instructions.Joins));
        Assert.Equal(TargetSpec.AnyTarget(), Assert.Single(frame.Targets));
        Assert.Equal(line, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), row));
        var written = DefinitionGenerator.Generate(row);
        Assert.Empty(written.Refusals);
        Assert.Contains("QuantityDef.SourcePower.Its", DefinitionSource.Write(written.Card!));
    }

    [Theory]
    [InlineData(Cast + ", it " + Damage + ".")]
    [InlineData(Cast + ", " + Counter + "target creature, then it " + Damage + ".")]
    [InlineData(Cast + ", " + Counter + "this creature, then target creature " + Damage + ".")]
    [InlineData(Cast + ", " + Counter + "this creature, then it deals damage equal to its toughness to any target.")]
    [InlineData(Cast + ", " + Counter + "this creature, then it deals damage equal to its power to up to one target creature.")]
    [InlineData("{T}: " + Counter + "this creature, then it " + Damage + ".")]
    [InlineData("Whenever another creature you control enters, it " + Damage + ".")]
    public void UnprovedDealersFramesAndAmountsAreRefused(string line) =>
        Assert.Null(DefinitionGenerator.Generate(Row(line)).Card);

    [Fact]
    public void TheExistingEntryReadingStillUsesTheEnteringCreature()
    {
        const string line = "Whenever a creature you control enters, it " + Damage + ".";
        var reading = Assert.IsType<LineReading>(Family.Read(Row(line), line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        Assert.IsType<EntryPowerDamagePartition>(TriggeredLinePartition.OwnerOf(frame));
        var damage = Assert.IsType<EffectDef.DealDamage>(frame.Effect);
        Assert.IsType<QuantityDef.TriggeringCreaturePower>(damage.Amount);
        Assert.IsType<Affected.TriggeringPermanent>(damage.Dealer);
    }

    private static CardEntity Row(string line) => new()
    {
        Name = "Fixture Dragon", TypeLine = "Creature — Dragon", ManaCost = "{R}", OracleText = line,
        Power = "3", Toughness = "3", Layout = "normal", JoinedPool = "2026-12-07",
    };
}
