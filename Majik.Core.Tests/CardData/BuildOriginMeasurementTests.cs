using System.Security.Cryptography;
using System.Text;
using Majik.Core.CardData;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #6099 — what recording whose each registration is costs, as numbers: the bytes and the CPU of building every
/// implemented card, and of making and playing a copy of a game whose decks are full of cards that register as
/// they are built. Run by hand (<c>MAJIK_ORIGIN_MEASURE=1</c>, Release) on a revision and on the one before it,
/// warm passes, and compare the <c>[ORIGIN-PERF]</c> lines: bytes are exact, CPU is noisy; the fingerprints of
/// the seeded games must be identical. Asserts nothing.
/// </summary>
[Collection(nameof(SandboxMeasurements))]
[Trait("Category", "Measurement")]
[Trait("NotAGuard", "a measurement, run by hand")]
public sealed class BuildOriginMeasurementTests(ITestOutputHelper output)
{
    private static readonly string[] Registering =
    [
        "Tranquil Cove", "Stinkweed Imp", "Serra's Emissary", "Life from the Loam", "Metallic Mimic", "Bloodsoaked Champion",
        "Orcish Bowmasters", "Emperor of Bones", "Blossoming Sands", "Master of Etherium", "Arcbound Ravager", "Star Pupil",
    ];

    [Fact]
    public async Task BuildsAndForks_ReportBytesAndCpu()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_ORIGIN_MEASURE") != "1") return;

        var names = EmbeddedCardRepository.Shared.Search(null, implementedOnly: true, limit: int.MaxValue)
            .Where(card => card.IsImplemented).Select(card => card.Name)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        for (var pass = 1; pass <= 3; pass++)
        {
            long bytes = 0;
            var cpu = TimeSpan.Zero;
            foreach (var chunk in names.Chunk(250))
            {
                using var game = new TestGame(carol: new());
                var before = GC.GetAllocatedBytesForCurrentThread();
                await Benchmark.OnceAsync(TimeSpan.MaxValue, () =>
                {
                    foreach (var name in chunk) game.Game.CreateCard(game.Alice, name);
                    return Task.CompletedTask;
                }, measured: elapsed => cpu += elapsed);
                bytes += GC.GetAllocatedBytesForCurrentThread() - before;
            }
            output.WriteLine(FormattableString.Invariant(
                $"[ORIGIN-PERF] builds pass={pass} cards={names.Count} bytesPerCard={bytes / names.Count} msPerCard={cpu.TotalMilliseconds / names.Count:F4}"));
        }

        var deck = Enumerable.Range(0, 40).Select(i => Registering[i % Registering.Length]).ToArray();
        foreach (var seed in Enumerable.Range(0, 10))
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var game = new TestGame(alice: new(Deck: deck), bob: new(Deck: deck), seed: seed);

            SandboxGame Fork() => SandboxGame.From(game.Players, new GameRandom(seed), _ => new DeterministicBotAgent(),
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);

            for (var i = 0; i < 20; i++) _ = Fork();
            const int forks = 100;
            var before = GC.GetAllocatedBytesForCurrentThread();
            var cpu = TimeSpan.Zero;
            await Benchmark.OnceAsync(TimeSpan.MaxValue, () =>
            {
                for (var i = 0; i < forks; i++) _ = Fork();
                return Task.CompletedTask;
            }, measured: elapsed => cpu += elapsed);
            var forkBytes = (GC.GetAllocatedBytesForCurrentThread() - before) / forks;

            await Play(Fork());
            const int games = 10;
            before = GC.GetAllocatedBytesForCurrentThread();
            var gameCpu = TimeSpan.Zero;
            SandboxGame? last = null;
            await Benchmark.OnceAsync(TimeSpan.MaxValue, async () =>
            {
                for (var i = 0; i < games; i++) await Play(last = Fork());
            }, measured: elapsed => gameCpu += elapsed);
            var gameBytes = (GC.GetAllocatedBytesForCurrentThread() - before) / games;

            var forkLine = FormattableString.Invariant(
                $"[ORIGIN-PERF] fork seed={seed} bytesPerFork={forkBytes} msPerFork={cpu.TotalMilliseconds / forks:F4} ");
            var gameLine = FormattableString.Invariant(
                $"bytesPerSixTurnGame={gameBytes} msPerSixTurnGame={gameCpu.TotalMilliseconds / games:F3} fingerprint={Digest(last!)}");
            output.WriteLine(forkLine + gameLine);
        }

        static async Task Play(SandboxGame sandbox) =>
            await sandbox.Driver.RunGameAsync(maxTurns: 6, startingPlayerIndex: 0);

        static string Digest(SandboxGame sandbox) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(StateFingerprint.Of(
                sandbox.Game.Players, sandbox.Game.Services.Stack, sandbox.Game.Services.Triggers.PendingCount,
                includeStackIdentity: true))))[..16];
    }
}
