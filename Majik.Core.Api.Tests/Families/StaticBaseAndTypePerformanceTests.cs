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
        var half = Measure(20);
        var full = Measure(40);
        full.Should().BeLessThanOrEqualTo(half * 23 / 10, $"20 creatures allocated {half:N0} bytes and 40 allocated {full:N0}");
    }

    private long Measure(int count)
    {
        using var game = new TestGame();
        var creatures = Enumerable.Range(0, count).Select(_ => (Permanent)game.Place(game.Alice, "Llanowar Elves")).ToArray();
        game.Place(game.Alice, "Kudo, King Among Bears");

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
        var bytes = AllocationMeasurement.MinimumBytes(() => Pass());
        Benchmark.Within(TimeSpan.FromMinutes(1), () =>
        {
            for (var i = 0; i < 50; i++) Pass();
        }, time => output.WriteLine($"{count} creatures: {time.TotalMilliseconds:F2} ms for 50 passes, {bytes:N0} bytes per pass"));
        creatures[1].GetEffectivePower().Should().Be(2);
        CurrentCharacteristics.HasSubtype(creatures[1], CardSubtype.Bear).Should().BeTrue();
        return bytes;
    }
}
