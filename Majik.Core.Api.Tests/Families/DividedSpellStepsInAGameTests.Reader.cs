using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DividedSpellStepsInAGameTests
{
    private const string Fixture = "Division Fixture";
    private const string Divide = Fixture + " deals 4 damage divided as you choose among any number of targets.";
    private const string Tap = "Tap two target permanents.";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheReaderAndWriterKeepTheSlotsInPrintedOrder(bool damageFirst)
    {
        var line = damageFirst ? $"{Divide} {Tap} Draw a card." : $"{Tap} {Divide} Draw a card.";
        var row = new CardEntity { Name = Fixture, Layout = "normal", ManaCost = "{R}", TypeLine = "Instant", OracleText = line };
        var family = new OrderedStepsSpellFamily();
        var reading = family.Read(row, line);
        Assert.NotNull(reading);
        Assert.Equal(line, family.TryRender(reading));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        var sequence = Assert.IsType<EffectDef.Instructions>(spell.Effect);
        var damage = Assert.Single(sequence.Steps.OfType<EffectDef.DivideDamage>());
        var tap = Assert.Single(sequence.Steps.OfType<EffectDef.Tap>());
        Assert.Equal(damageFirst ? 0 : 1, damage.TargetSlot);
        Assert.Equal(damageFirst ? 1 : 0, Assert.IsType<Affected.Target>(tap.Who).Slot);
    }

    [Theory]
    [InlineData("Tap up to two target permanents.")]
    [InlineData("Tap two other target permanents.")]
    [InlineData("Target opponent gains 5 life.")]
    public void AChangedSecondClauseStaysUnread(string clause)
    {
        var line = $"{Divide} {clause} Draw a card.";
        var row = new CardEntity { Name = Fixture, Layout = "normal", ManaCost = "{R}", TypeLine = "Instant", OracleText = line };
        Assert.Null(new OrderedStepsSpellFamily().Read(row, line));
    }

    [Fact]
    public void MoreThanOneDivisionIsRefusedByTheReaderAndTheDefinition()
    {
        var line = $"{Divide} {Divide} {Tap}";
        var row = new CardEntity { Name = Fixture, Layout = "normal", ManaCost = "{R}", TypeLine = "Instant", OracleText = line };
        Assert.Null(new OrderedStepsSpellFamily().Read(row, line));
        var spec = TargetSpec.AnyTarget() with { Min = 0, Max = 4 };
        var effect = new EffectDef.Instructions(Seq.Of<EffectDef>(
            new EffectDef.DivideDamage(0, new QuantityDef.Fixed(4)),
            new EffectDef.DivideDamage(1, new QuantityDef.Fixed(4))))
        {
            Joins = Seq.Of(EffectDef.StepJoin.Sentence),
        };

        Assert.Throws<ArgumentException>(() => new SpellDef(Seq.Of(spec, spec), effect));
    }
}
