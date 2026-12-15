using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Opt-in seeded CPU and allocation measurements")]
public sealed class ActivatedLootLandMeasurements(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Measurement")]
    public async Task AgnaResolutions_ReportWorkAndFingerprint()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_LOOT_MEASURE") != "1") return;

        await Run(16, 16, report: false);
        await Run(64, 16, report: false);
        foreach (var (resolutions, hand) in new[] { (1, 16), (16, 16), (64, 16), (64, 1), (64, 64) })
            await Run(resolutions, hand, report: true);
    }

    private async Task Run(int resolutions, int hand, bool report)
    {
        const int seed = 101;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var game = new TestGame(new TestSeat(Deck: [.. Enumerable.Repeat("Forest", resolutions)]), seed: seed);
        var land = (Permanent)game.Place(game.Alice, "Agna Qel'a");
        var ability = Assert.Single(land.Abilities.OfType<ActivatedAbility>());
        for (var i = 0; i < hand; i++) game.Place(game.Alice, "Island", ZoneType.Hand);
        var drawn = game.Record<CardDrawnEvent>();
        var discarded = game.Record<DiscardedEvent>();
        var discardMoves = game.Record<CardMovedEvent>();
        var log = new DecisionLog();
        log.Attach(game.Game);
        var counts = 0;
        var attempts = 0;
        game.Services.Replacements.Register(new LambdaReplacement<DrawCountIntent>(
            (_, _) => { counts++; return false; }, (intent, _) => intent));
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (_, _) => { attempts++; return false; }, (intent, _) => intent));

        using var process = Process.GetCurrentProcess();
        long allocated = 0;
        var cpu = TimeSpan.Zero;
        var wall = TimeSpan.Zero;
        for (var i = 0; i < resolutions; i++)
        {
            Fx.Untap(land);
            game.AddMana(game.Alice, "{2}{U}");
            game.Script(game.Alice).QueueFromHand(options => options.Single(card => card.Name == "Forest"));
            Assert.True(await game.ActivateAsync(game.Alice, ability));
            var bytesBefore = GC.GetTotalAllocatedBytes(precise: true);
            var cpuBefore = process.TotalProcessorTime;
            await Benchmark.OnceAsync(TimeSpan.FromSeconds(5), game.ResolveAsync, elapsed => wall += elapsed);
            cpu += process.TotalProcessorTime - cpuBefore;
            allocated += GC.GetTotalAllocatedBytes(precise: true) - bytesBefore;
        }

        var prompts = log.Entries.Select(e => e.Decision).OfType<ChooseOne<ICard>>()
            .Where(d => d.Context.Reason == DecisionReason.FromHand).ToArray();
        Assert.Equal(resolutions, prompts.Length);
        Assert.All(prompts, d => Assert.Equal(hand + 1, d.Options.Count));
        Assert.Equal(resolutions, counts);
        Assert.Equal(resolutions, attempts);
        Assert.Equal(resolutions, drawn.Count);
        Assert.Equal(resolutions, discarded.Count);
        // Draws enter the hand through Fx.CompleteDraw and publish CardDrawnEvent.
        Assert.Equal(discarded.Select(e => e.Card), discardMoves.Select(e => e.Card));
        Assert.Equal(drawn.Select(e => e.Card), discarded.Select(e => e.Card));

        if (!report) return;
        var state = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state)))[..16];
        output.WriteLine(FormattableString.Invariant(
            $"[LOOT-MEASURE] n={resolutions} hand={hand} ms={wall.TotalMilliseconds:F3} cpuMs={cpu.TotalMilliseconds:F3} bytes={allocated} fingerprint={fingerprint} prompts={prompts.Length} countPasses={counts} attempts={attempts} moves={drawn.Count + discardMoves.Count} draws={drawn.Count} discards={discarded.Count}"));
    }
}
