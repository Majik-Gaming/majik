using System.Diagnostics;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticGoadInAGameTests
{
    [Fact]
    public void CachedGroupGoadScalesAcrossOneHundredAttackers()
    {
        using var process = Process.GetCurrentProcess();
        var resolved = Measure(statics: false);
        var continuous = Measure(statics: true);

        Assert.Equal(resolved.Weight, continuous.Weight);
        Assert.True(continuous.Bytes <= 2 * resolved.Bytes,
            $"Static goad allocated {continuous.Bytes} bytes and resolved goad allocated {resolved.Bytes} bytes.");
        output.WriteLine($"100 attackers, four seats and four goaders. Resolved: {resolved.Bytes:N0} bytes, {resolved.Cpu.TotalMilliseconds:F3} ms CPU. "
            + $"Static: {continuous.Bytes:N0} bytes, {continuous.Cpu.TotalMilliseconds:F3} ms CPU.");

        (long Bytes, TimeSpan Cpu, int Weight) Measure(bool statics)
        {
            using var floor = TestGame.AtLeastSeats(4);
            using var game = new TestGame();
            var attackers = Enumerable.Range(0, 100).Select(_ => Ready(game, game.Bob)).ToArray();
            if (statics)
            {
                foreach (var goader in game.Players) Source(game, "Creatures are goaded.").ChangeController(goader);
            }
            else
            {
                foreach (var goader in game.Players)
                    foreach (var attacker in attackers) Assert.True(game.Game.Goad(goader, attacker));
            }
            const int declarationsPerSample = 32;
            var samples = new long[10];
            var cpu = new TimeSpan[10];
            var weights = 0;
            for (var i = -5; i < samples.Length; i++)
            {
                var start = process.TotalProcessorTime;
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var declaration = 0; declaration < declarationsPerSample; declaration++)
                {
                    game.Services.Effects.BumpGeneration();
                    var request = Request(game);
                    weights = request.RequirementsToObey;
                    foreach (var attacker in attackers)
                        foreach (Player player in game.Players)
                            if (player != game.Bob) weights += request.RequirementsObeyed(attacker, player);
                }
                var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                var elapsed = process.TotalProcessorTime - start;
                if (i < 0) continue;
                samples[i] = bytes / declarationsPerSample;
                cpu[i] = elapsed / declarationsPerSample;
            }
            Array.Sort(samples);
            Array.Sort(cpu);
            return (samples[5], cpu[5], weights);
        }
    }
}
