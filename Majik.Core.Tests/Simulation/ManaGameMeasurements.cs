using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Majik.Core.Abilities;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

[Collection(nameof(SandboxMeasurements))]
public sealed class ManaGameMeasurements(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Measurement")]
    public async Task SeededGamesAndManaOffers_ReportCpuAllocationsAndFingerprints()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_MANA_MEASURE") != "1") return;
        using var process = Process.GetCurrentProcess();

        foreach (var seats in new[] { 2, 4 })
        {
            for (int seed = 1; seed <= 4; seed++) _ = await Play(seats, seed);
            var fingerprints = new List<string>();
            const int games = 20;
            for (int seed = 101; seed < 101 + games; seed++)
                fingerprints.Add((await Play(seats, seed, fingerprint: true))!);
            var fingerprint = Digest(string.Join('\n', fingerprints));
            var bytes = GC.GetTotalAllocatedBytes(precise: true);
            var cpu = process.TotalProcessorTime;
            for (int seed = 101; seed < 101 + games; seed++) _ = await Play(seats, seed);
            Report($"seats={seats}", games, bytes, cpu, fingerprint);
        }

        foreach (var sources in new[] { 1, 8, 32 })
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(103));
            using var game = new TestGame(seed: 103);
            var payable = ManaCost.Parse("{U}");
            for (int i = 0; i < sources; i++)
            {
                var source = game.Place(game.Alice, "Wastes");
                source.AddAbility(new ManaAbility(source, game.Alice, payable,
                    ManaRead.Cost(static () => true), ManaAbilityCosts.PayEnergy(1)));
            }
            game.Alice.GainEnergy(1);
            var resolver = new ManaPaymentResolver(game.Services.Effects);
            var impossible = ManaCost.Parse("{U}{U}");
            const int offers = 100;
            var before = Fingerprint(game);
            var fingerprint = Digest(before);
            for (int i = 0; i < 10; i++) CheckOffer();
            var bytes = GC.GetTotalAllocatedBytes(precise: true);
            var cpu = process.TotalProcessorTime;
            for (int i = 0; i < offers; i++) CheckOffer();
            Report($"sources={sources}", offers, bytes, cpu, fingerprint);
            Assert.Equal(before, Fingerprint(game));

            void CheckOffer()
            {
                Assert.True(resolver.CanAutoPay(game.Alice, payable));
                Assert.False(resolver.CanAutoPay(game.Alice, impossible));
            }
        }

        void Report(string workload, int samples, long bytes, TimeSpan cpu, string fingerprint)
        {
            var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds / samples;
            var allocated = (GC.GetTotalAllocatedBytes(precise: true) - bytes) / samples;
            output.WriteLine(FormattableString.Invariant(
                $"[MANA-MEASURE] {workload} n={samples} cpuMs={cpuMs:F4} bytes={allocated} fingerprint={fingerprint}"));
        }
    }

    private static async Task<string?> Play(int seats, int seed, bool fingerprint = false)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 12), .. Enumerable.Repeat("Lightning Bolt", 4)]);
        using var game = new TestGame(seat, seat, carol: seats == 4 ? seat : null,
            dave: seats == 4 ? seat : null, seed: seed, playersGame: true);
        foreach (var player in game.Players) game.SetAgent(player, new HeuristicBotAgent());
        var result = await game.PlayFromStartAsync(turns: 60);
        Assert.NotNull(result.Winner);
        Assert.Contains(game.Players, player => player.Zones.Graveyard.GetCards().Any(card => card.Name == "Lightning Bolt"));
        return fingerprint ? $"{result.TurnsPlayed}/{result.Winner.Name}\n{Fingerprint(game)}" : null;
    }

    private static string Fingerprint(TestGame game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    private static string Digest(string state) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(state)))[..16];
}
