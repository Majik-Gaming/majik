using System.Diagnostics;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DistinctNameCountInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(10)]
    [InlineData(100)]
    public void TwentyWatchersShareOneCountPerBoardChange(int lands)
    {
        using var game = Seats(4);
        var effects = game.Services.Effects;
        var island = (Permanent)game.Place(game.Alice, "Island");
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        for (var i = 2; i < lands; i++) game.Place(game.Alice, "Island");
        var watchers = Enumerable.Range(0, 20)
            .Select(_ => (Creature)game.Place(game.Alice, "Awakened Amalgam")).ToArray();

        var before = effects.SharedCountsTaken;
        Check(2);
        var read = effects.SharedCountsTaken;
        Assert.InRange(read - before, 0, 1);
        Check(2);
        Assert.Equal(read, effects.SharedCountsTaken);

        var copy = CopyEffects.RegisterCopy(effects, forest, island);
        Check(1);
        Assert.Equal(read + 1, effects.SharedCountsTaken);
        effects.Unregister(copy);
        Check(2);
        Assert.Equal(read + 2, effects.SharedCountsTaken);

        if (!Benchmark.Enabled) return;
        using var process = Process.GetCurrentProcess();
        const int passes = 100;
        var fingerprint = Fingerprint();
        Measure("unchanged", Read);
        Assert.Equal(fingerprint, Fingerprint());
        Measure("copy and restore", () =>
        {
            var effect = CopyEffects.RegisterCopy(effects, forest, island);
            var total = Read();
            effects.Unregister(effect);
            return total + Read();
        });

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        void Check(int expected)
        {
            Assert.Equal(expected * watchers.Length * 2, Read());
        }

        int Read()
        {
            var total = 0;
            foreach (var watcher in watchers)
                total += watcher.GetEffectivePower() + watcher.GetEffectiveToughness();
            return total;
        }

        void Measure(string state, Func<int> sample)
        {
            var expected = sample();
            for (var warmup = 0; warmup < 5; warmup++) Assert.Equal(expected, sample());
            var measurements = new (long Bytes, double Cpu)[10];
            for (var i = 0; i < measurements.Length; i++)
            {
                var cpu = process.TotalProcessorTime;
                var bytes = GC.GetAllocatedBytesForCurrentThread();
                var total = 0;
                for (var pass = 0; pass < passes; pass++) total += sample();
                measurements[i] = (GC.GetAllocatedBytesForCurrentThread() - bytes, (process.TotalProcessorTime - cpu).TotalMilliseconds);
                Assert.Equal(expected * passes, total);
            }
            output.WriteLine($"{lands} lands, {watchers.Length} watchers, {state}: " +
                $"{Median(measurements.Select(m => (double)m.Bytes)) / passes:N0} bytes, " +
                $"{Median(measurements.Select(m => m.Cpu)) / passes:F3} ms process CPU per pass");
        }

        static double Median(IEnumerable<double> values)
        {
            var ordered = values.Order().ToArray();
            return (ordered[4] + ordered[5]) / 2;
        }
    }
}
