using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class TargetDrawDiscardScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(100)]
    public async Task WistfulThinking_OneHundredIndependentResolutions(int hand)
    {
        for (var seed = 0; seed < 100; seed++)
        {
            using var game = new TestGame(bob: new(Deck: ["Forest", "Swamp", "Plains"]), seed: seed);
            game.SetTurn(game.Alice);
            for (var i = 0; i < hand; i++) game.Place(game.Bob, "Island", ZoneType.Hand);
            var draws = game.Record<CardDrawnEvent>();
            var discards = game.Record<DiscardedEvent>();

            await ScenarioKit.Cast(game, game.Alice, "Wistful Thinking", "2U", game.Bob);
            await game.ResolveAsync();

            draws.Should().HaveCount(2).And.OnlyContain(e => e.Player == game.Bob);
            discards.Should().HaveCount(Math.Min(4, hand + 2)).And.OnlyContain(e => e.Player == game.Bob);
            game.Bob.Zones.Hand.Count.Should().Be(Math.Max(0, hand - 2));
        }
    }

    [Fact]
    [Trait("Category", "Measurement")]
    public async Task ControllerLootMeasurement()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_DRAW_DISCARD_MEASURE") != "1") return;
        for (var seed = 0; seed < 5; seed++) await Play(seed);

        using var process = Process.GetCurrentProcess();
        var beforeCpu = process.TotalProcessorTime;
        var beforeBytes = GC.GetTotalAllocatedBytes(precise: true);
        var games = new string[10];
        for (var seed = 0; seed < games.Length; seed++) games[seed] = await Play(seed);
        var cpu = process.TotalProcessorTime - beforeCpu;
        var bytes = GC.GetTotalAllocatedBytes(precise: true) - beforeBytes;
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", games))));
        output.WriteLine(FormattableString.Invariant(
            $"Controller loot: {cpu.TotalMilliseconds / games.Length:F2} CPU ms/game, {bytes / games.Length} bytes/game, {fingerprint}"));

        static async Task<string> Play(int seed)
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var game = new TestGame(alice: new(Deck: ["Forest", "Swamp", "Plains"]), seed: seed);
            game.SetTurn(game.Alice);
            game.Place(game.Alice, "Island", ZoneType.Hand);
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
            var drew = game.Record<CardDrawnEvent>();
            var discarded = game.Record<DiscardedEvent>();
            await ScenarioKit.Cast(game, game.Alice, "Careful Study", "U");
            await game.ResolveAsync();
            drew.Should().HaveCount(2);
            discarded.Should().HaveCount(2);
            return StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        }
    }
}
