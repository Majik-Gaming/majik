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
    [InlineData(Cast + ", " + Counter + "this creature, then it " + Damage + ".",
        "it", EffectDef.StepJoin.CommaThen)]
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
    [InlineData("{T}: " + Counter + "this creature, then it " + Damage + ".")]
    public void UnprovedDealersFramesAndAmountsAreRefused(string line) =>
        Assert.Null(DefinitionGenerator.Generate(Row(line)).Card);

    [Fact]
    public void JoinedDamageCanLeaveItsRecipientUnchosen()
    {
        const string line = Cast + ", " + Counter + "this creature, then it deals damage equal to its power to up to one target creature.";
        var reading = Assert.IsType<LineReading>(Family.Read(Row(line), line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        var damage = Assert.IsType<EffectDef.DealDamage>(Assert.IsType<EffectDef.Instructions>(frame.Effect).Steps[1]);
        Assert.Equal(QuantityDef.SourcePower.Its, damage.Amount);
        Assert.Null(damage.Dealer);
        var target = Assert.Single(frame.Targets);
        Assert.Equal((0, 1), (target.Min, target.Max));
        Assert.Equal(line, Family.TryRender(reading));
    }

    [Theory]
    [InlineData("Enchantment", "Whenever a creature you control enters, this enchantment deals damage equal to its power to any target.")]
    [InlineData("Artifact", "Whenever a creature you control enters, this artifact deals damage equal to its power to any target.")]
    [InlineData("Artifact", "When this artifact enters, it deals damage equal to its power to any target.")]
    [InlineData("Artifact", "{T}: This artifact deals damage equal to its power to any target.")]
    [InlineData("Enchantment", "Whenever a creature you control enters, Fixture Dragon deals damage equal to its power to any target.")]
    [InlineData("Enchantment", "Whenever a creature you control enters, target creature gets +X/+X until end of turn, where X is this enchantment's power.")]
    public void SourceBodyReadingsRefuseNoncreatures(string type, string line)
    {
        var row = Row(line);
        row.TypeLine = type;
        Assert.Null(DefinitionGenerator.Generate(row).Card);
    }

    [Fact]
    public void AViewOfTheSourcesPowerAlsoReadsForAVehicle()
    {
        const string line = "{1}: This Vehicle deals damage equal to its power to any target.";
        var row = Row(line);
        row.TypeLine = "Artifact — Vehicle";
        var family = new TargetedDamageActivationFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, line));
        var effect = Assert.IsType<EffectDef.DealDamage>(family.From(reading)!.Effect);
        Assert.Equal(QuantityDef.SourcePower.Its, effect.Amount);
        Assert.Equal(line, family.TryRender(reading));
    }

    [Fact]
    public void ACreatureEventCanSupplyAValueToANoncreatureSource()
    {
        const string line = "Whenever a creature you control enters, this enchantment deals damage equal to that creature's power to any target.";
        var row = Row(line);
        row.TypeLine = "Enchantment";
        var reading = Assert.IsType<LineReading>(Family.Read(row, line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        var damage = Assert.IsType<EffectDef.DealDamage>(frame.Effect);
        Assert.IsType<QuantityDef.TriggeringCreaturePower>(damage.Amount);
        Assert.Null(damage.Dealer);
    }

    [Theory]
    [InlineData("a", false)]
    [InlineData("another", true)]
    public void TheEntryReadingUsesTheEnteringCreature(string article, bool another)
    {
        var line = $"Whenever {article} creature you control enters, it {Damage}.";
        var reading = Assert.IsType<LineReading>(Family.Read(Row(line), line));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        Assert.Equal(another ? WatchedEventPartition.Name : EntryPowerDamagePartition.Name,
            TriggeredLinePartition.OwnerOf(frame)?.Id);
        Assert.Equal(another, Assert.IsType<TriggerDef.ObjectEnters>(frame.When).Another);
        Assert.Equal(line, Family.TryRender(reading));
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
