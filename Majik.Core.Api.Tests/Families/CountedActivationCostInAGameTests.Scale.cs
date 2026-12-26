using System.Diagnostics;
using Majik.Core.Abilities;
using Majik.Core.Game.Offering;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedActivationCostInAGameTests
{
    [Theory]
    [InlineData(25, 20)]
    [InlineData(50, 20)]
    [InlineData(100, 20)]
    [InlineData(100, 10)]
    public void OffersAtScaleCountTheBattlefieldForEachAbility(int artifacts, int abilities)
    {
        using var game = Position(4);
        var sources = new ActivatedAbility[abilities];
        for (var i = 0; i < sources.Length; i++) sources[i] = Ability(Put(game, Logbook));
        for (var i = sources.Length; i < artifacts; i++) Put(game, "Ornithopter");
        game.AddMana(game.Alice, "U");
        var context = game.Context(game.Alice);
        var fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var dryRun = new OfferDryRun(context, game.Services.Effects);
        Assert.All(sources, ability => Assert.Null(dryRun.WhyNotActivate(ability)));
        Assert.Equal(fingerprint, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));

        if (!Benchmark.Enabled) return;
        using var process = Process.GetCurrentProcess();
        const int batches = 128;
        for (var warmup = 0; warmup < 5; warmup++) _ = ReadBatch();
        var measurements = new (long Bytes, double Cpu)[10];
        for (var pass = 0; pass < measurements.Length; pass++)
        {
            var cpu = process.TotalProcessorTime;
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var offered = ReadBatch();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            var elapsed = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            measurements[pass] = (allocated, elapsed);
            Assert.Equal(batches * abilities, offered);
        }
        var medianBytes = (measurements.Select(m => m.Bytes).Order().ElementAt(4)
            + measurements.Select(m => m.Bytes).Order().ElementAt(5)) / 2.0;
        var medianCpu = (measurements.Select(m => m.Cpu).Order().ElementAt(4)
            + measurements.Select(m => m.Cpu).Order().ElementAt(5)) / 2;
        output.WriteLine($"{artifacts} artifacts, {abilities} abilities: {medianBytes / batches:N0} bytes and " +
            $"{medianCpu / batches:F3} ms process CPU per offer pass");

        int ReadBatch()
        {
            var offered = 0;
            for (var batch = 0; batch < batches; batch++)
            {
                var dry = new OfferDryRun(context, game.Services.Effects);
                foreach (var ability in sources)
                    if (dry.WhyNotActivate(ability) is null) offered++;
            }
            return offered;
        }
    }
}
