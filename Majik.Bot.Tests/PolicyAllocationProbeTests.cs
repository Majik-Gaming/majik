using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

public sealed class PolicyAllocationProbeTests
{
    [Fact]
    public async Task ReportColdAndWarmDecisionBytes()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_POLICY_ALLOCATION_REPORT") is not { } output) return;
        using var game = new TestGame();
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Mountain");
        var spell = game.Place(game.Alice, "Fireball", ZoneType.Hand);
        game.Place(game.Alice, "Prodigal Pyromancer");
        var crowded = Enumerable.Range(0, 100).Select(_ => (object)game.Place(game.Bob, "Grizzly Bears")).ToArray();
        game.SetTurn(game.Alice, StepStateType.PreCombatMain);
        var ctx = game.Context();
        var results = new List<string>();
        var selected = bool.TryParse(Environment.GetEnvironmentVariable("MAJIK_POLICY_ALLOCATION_CLIENT"), out var only)
            ? new[] { only } : new[] { false, true };

        foreach (var client in selected)
        {
            IPlayerAgent NewBot() => client
                ? BotSeat.Create(game.Alice, new BotConfig("Burn", RandomSeed: 0))
                : new HeuristicBotAgent();
            var bot = NewBot();
            var players = new object[] { game.Bob };
            var coldRequest = new TargetRequest("target player", 1, 1, players);
            var cold = await AllocationMeasurement.ObserveProcessBytesAsync(() => bot.ChooseTargetsAsync(ctx, coldRequest));
            results.Add($"{client} cold target {cold}");

            foreach (var count in new[] { 0, 1, 100 })
            {
                var targets = count == 100 ? crowded : players.Take(count).ToArray();
                var request = new TargetRequest("any target", 1, 1, targets);
                Record($"target {count}", () => { _ = bot.ChooseTargetsAsync(ctx, request).GetAwaiter().GetResult(); });
            }

            Record("X", () => { _ = bot.ChooseXAsync(ctx, spell).GetAwaiter().GetResult(); });
            // Each seat answers once. Repeated requests without playing the
            // action would make the engine bot remember a failed proposal.
            const int repeats = 32;
            var fresh = new IPlayerAgent[repeats];
            var action = (await NewBot().ChoosePriorityActionAsync(ctx)).GetType().Name;
            var priority = AllocationMeasurement.MeasureBytes(() =>
            {
                foreach (var seat in fresh) _ = seat.ChoosePriorityActionAsync(ctx).GetAwaiter().GetResult();
            }, beforeEachPass: () =>
            {
                for (var i = 0; i < fresh.Length; i++) fresh[i] = NewBot();
            });
            results.Add($"{client} priority {action} {priority.RequireClean() / repeats}");

            void Record(string label, Action decide)
            {
                var samples = AllocationMeasurement.MeasureBytes(() =>
                {
                    for (var i = 0; i < repeats; i++) decide();
                });
                results.Add($"{client} {label} {samples.RequireClean() / repeats}");
            }
        }
        await File.WriteAllLinesAsync(output, results);
    }
}
