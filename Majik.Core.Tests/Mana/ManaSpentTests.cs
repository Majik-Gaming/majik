using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.Mana;

/// <summary>#5665 step 1 — the reads of the record of the mana spent (CR 118.10, 601.2h).</summary>
public sealed class ManaSpentTests
{
    private static readonly ObjectRef Forest = new(Guid.NewGuid(), 1);
    private static readonly ObjectRef Treasure = new(Guid.NewGuid(), 1);

    private static ManaUnit Unit(ManaColor color, ObjectRef source, bool snow = false) =>
        new(color, source, null, null, ManaDuration.Step) { Snow = snow };

    [Fact]
    public void NothingSpent_IsTheOneEmptyRecord()
    {
        ManaSpent.Of([]).Should().BeSameAs(ManaSpent.None);
        ManaSpent.None.Total.Should().Be(0);
        ManaSpent.None.IsEmpty.Should().BeTrue();
        ManaSpent.None.DistinctColors.Should().BeEmpty();
    }

    [Fact]
    public void TheReads_AreDerivedFromTheUnitsSpent()
    {
        var spent = ManaSpent.Of([
            Unit(ManaColor.Green, Forest), Unit(ManaColor.Green, Forest), Unit(ManaColor.Red, Treasure),
            Unit(ManaColor.Colorless, Treasure, snow: true), Unit(ManaColor.White, default)]);

        spent.Total.Should().Be(5);
        spent.IsEmpty.Should().BeFalse();
        spent.OfColor(ManaColor.Green).Should().Be(2);
        spent.OfColor(ManaColor.Colorless).Should().Be(1);
        spent.OfColor(ManaColor.Blue).Should().Be(0);
        spent.DistinctColors.Should().Equal(ManaColor.Green, ManaColor.Red, ManaColor.White);
        spent.Snow.Should().Be(1);
        spent.From(Forest).Should().Be(2);
        spent.From(Treasure).Should().Be(2);
        spent.From(new ObjectRef(Guid.NewGuid(), 1)).Should().Be(0);
    }

    [Fact]
    public void TwoRecordsOfTheSameUnits_AreEqual_AndANewUnitDiffers()
    {
        var one = ManaSpent.Of([Unit(ManaColor.Red, Forest), Unit(ManaColor.Colorless, Forest)]);
        var same = ManaSpent.Of([Unit(ManaColor.Red, Forest), Unit(ManaColor.Colorless, Forest)]);
        var other = ManaSpent.Of([Unit(ManaColor.Red, Forest), Unit(ManaColor.Red, Forest)]);

        one.Should().Be(same);
        one.GetHashCode().Should().Be(same.GetHashCode());
        one.Should().NotBe(other);
    }
}
