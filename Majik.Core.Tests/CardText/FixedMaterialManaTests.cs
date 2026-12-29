using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class FixedMaterialManaTests
{
    [Theory]
    [InlineData("Sacrifice a Goblin: Add {R}.", false, typeof(CostDef.Sacrifice))]
    [InlineData("{T}, Sacrifice a creature: Add {B}{B}.", true, typeof(CostDef.Sacrifice))]
    [InlineData("{T}, Tap an untapped creature you control: Add one mana of any color.", true, typeof(CostDef.TapPermanents))]
    [InlineData("Tap three untapped Elves you control: Add {G}{G}{G}.", false, typeof(CostDef.TapPermanents))]
    public void ReadsTheWholePrintedPriceAndOutput(string printed, bool tap, Type price)
    {
        var read = Assert.IsType<FixedManaActivation>(FixedManaActivation.Read(printed, null));
        Assert.Equal(printed, read.Print());
        var frame = read.Define();
        Assert.IsType(price, frame.MaterialCost);
        Assert.Equal(tap, frame.Tap);
        Assert.False(frame.IsPlainMana);
    }

    [Theory]
    [InlineData("{1}, Sacrifice a creature: Add {R}.")]
    [InlineData("Sacrifice a creature, Tap an untapped creature you control: Add {R}.")]
    [InlineData("Tap an untapped creature you control: Add {R} for each creature you control.")]
    public void OtherCostAndOutputCombinationsRemainUnclaimed(string printed) =>
        Assert.Null(FixedManaActivation.Read(printed, null));
}
