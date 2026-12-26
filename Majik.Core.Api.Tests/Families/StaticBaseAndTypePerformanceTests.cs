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
    // A fresh generation for every pass. As in StaticBonusPerformanceTests, compare allocations
    // in the guard and report elapsed time independently of the load on the runner.
    [Fact]
    public void OneGroupEffectOnFortyCreaturesCostsAtMostOneFifthMoreThanAnAnthem()
    {
        var anthem = Measure("Glorious Anthem");
        var group = Measure("Kudo, King Among Bears");
        group.Should().BeLessThanOrEqualTo(anthem * 12 / 10);
    }

    private long Measure(string name)
    {
        using var game = new TestGame();
        var creatures = Enumerable.Range(0, 40).Select(_ => (Permanent)game.Place(game.Alice, "Llanowar Elves")).ToArray();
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
        long bytes = 0;
        Benchmark.Within(TimeSpan.FromMinutes(1), () =>
        {
            var start = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 50; i++) Pass();
            bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        }, time => output.WriteLine($"{name}: {time.TotalMilliseconds:F2} ms, {bytes} bytes for 50 passes"));
        creatures[1].GetEffectivePower().Should().Be(2);
        CurrentCharacteristics.HasSubtype(creatures[1], CardSubtype.Bear).Should().Be(name != "Glorious Anthem");
        return bytes;
    }
}
