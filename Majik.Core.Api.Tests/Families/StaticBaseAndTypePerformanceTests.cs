using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class StaticBaseAndTypePerformanceTests(ITestOutputHelper output)
{
    [Fact]
    public void SettingBaseSizeAndTypeScalesWhenCreaturesDouble()
    {
        var anthem = Measure(40, "Glorious Anthem").ForGrowthBaseline("An anthem over 40 creatures.");
        var group = Measure(40);
        group.AtMost(anthem * 12 / 10, $"Base type and size for 40 creatures against {anthem:N0} bytes for an anthem.");
        var half = Measure(20).ForGrowthBaseline("Base type and size for 20 creatures.");
        group.AtMost(half * 23 / 10, $"Base type and size for 40 creatures against {half:N0} bytes for 20.");
    }

    private AllocationMeasurement.Samples Measure(int count, string name = "Kudo, King Among Bears")
    {
        using var game = new TestGame();
        var creatures = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, "Llanowar Elves")).ToArray();
        game.Place(game.Alice, name);

        int Pass()
        {
            CountersService.Add(creatures[0], CounterType.PlusOnePlusOne);
            var sum = 0;
            foreach (var creature in creatures)
                sum += creature.GetEffectivePower() + creature.GetEffectiveToughness()
                    + (CurrentCharacteristics.HasSubtype(creature, CardSubtype.Bear) ? 1 : 0);
            return sum;
        }

        for (var i = 0; i < 10; i++) Pass();
        var bytes = AllocationMeasurement.MeasureBytes(() => Pass());
        Benchmark.Within(TimeSpan.FromMinutes(1), () =>
        {
            for (var i = 0; i < 50; i++) Pass();
        }, time => output.WriteLine($"{count} creatures: {time.TotalMilliseconds:F2} ms for 50 passes"));
        creatures[1].GetEffectivePower().Should().Be(2);
        CurrentCharacteristics.HasSubtype(creatures[1], CardSubtype.Bear).Should().Be(name != "Glorious Anthem");
        return bytes;
    }
}
