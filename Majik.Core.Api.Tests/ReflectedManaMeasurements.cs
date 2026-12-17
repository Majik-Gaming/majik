using System.Diagnostics;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Majik.Core.Zones;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests;

/// <summary>Cost of the "could produce" judge (Rule 106.7). Runs only with MAJIK_MANA_MEASURE=1; the
/// decks without reflecting lands are Core.Tests' <c>ManaGameMeasurements</c>.</summary>
public sealed class ReflectedManaMeasurements(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Measurement")]
    public async Task ReflectingGamesAndOffers_ReportCpuAndAllocations()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_MANA_MEASURE") != "1") return;
        using var process = Process.GetCurrentProcess();

        // Orchard and Fellwar Stone in every deck: the mana differs between engines, so compare per turn.
        for (int seed = 1; seed <= 20; seed++) _ = await Play(seed);
        const int games = 200;
        var turns = 0;
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        var cpu = process.TotalProcessorTime;
        for (int seed = 101; seed < 101 + games; seed++) turns += await Play(seed);
        var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - bytes;
        output.WriteLine(FormattableString.Invariant(
            $"[REFLECT-MEASURE] games={games} turns={turns} cpuMsPerTurn={cpuMs / turns:F4} bytesPerTurn={allocated / turns}"));

        // Scale case: one legal-action pass, four seats with 25 lands each.
        foreach (var reflecting in new[] { 0, 8 })
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(103));
            var seat = new TestSeat();
            using var game = new TestGame(seat, seat, carol: seat, dave: seat, seed: 103);
            foreach (var player in game.Players)
            {
                for (int i = 0; i < 25 - reflecting; i++) game.Place(player, i % 2 == 0 ? "Mountain" : "Wastes");
                for (int i = 0; i < reflecting; i++)
                    game.Place(player, i % 2 == 0 ? "Exotic Orchard" : "Reflecting Pool");
            }
            game.SetTurn(game.Alice);
            game.Place(game.Alice, "Lightning Bolt", ZoneType.Hand);
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);

            const int passes = 200;
            var actions = 0;
            for (int i = 0; i < 20; i++) actions = Pass();
            var passBytes = GC.GetTotalAllocatedBytes(precise: true);
            var passCpu = process.TotalProcessorTime;
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < passes; i++) _ = Pass();
            clock.Stop();
            var passCpuMs = (process.TotalProcessorTime - passCpu).TotalMilliseconds / passes;
            var passAllocated = (GC.GetTotalAllocatedBytes(precise: true) - passBytes) / passes;
            output.WriteLine(FormattableString.Invariant(
                $"[REFLECT-MEASURE] scale reflecting={reflecting} passes={passes} actions={actions} cpuMs={passCpuMs:F4} wallMs={clock.Elapsed.TotalMilliseconds / passes:F4} bytes={passAllocated}"));

            int Pass()
            {
                var legal = PriorityLegalActions.Build(game.Context(game.Alice), game.Services.Effects);
                return legal.CastableCardIds.Count;
            }
        }
    }

    private static async Task<int> Play(int seed)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var seat = new TestSeat(Deck: [
            .. Enumerable.Repeat("Mountain", 8), .. Enumerable.Repeat("Exotic Orchard", 4),
            .. Enumerable.Repeat("Fellwar Stone", 4), .. Enumerable.Repeat("Lightning Bolt", 4)]);
        using var game = new TestGame(seat, seat, carol: seat, dave: seat, seed: seed, playersGame: true);
        foreach (var player in game.Players) game.SetAgent(player, new HeuristicBotAgent());
        var result = await game.PlayFromStartAsync(turns: 60);
        Assert.NotNull(result.Winner);
        return result.TurnsPlayed;
    }
}
