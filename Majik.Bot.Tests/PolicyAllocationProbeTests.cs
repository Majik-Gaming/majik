using Majik.Core.Players;
using Majik.Core.Players.Agents;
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

        using var targeting = new TestGame();
        targeting.SetTurn(targeting.Alice);
        var crowded = Enumerable.Range(0, 100).Select(_ => (object)targeting.Place(targeting.Bob, "Grizzly Bears")).ToArray();
        var targetContext = targeting.Context();

        using var casting = new TestGame();
        casting.SetTurn(casting.Alice);
        for (var i = 0; i < 4; i++) casting.Place(casting.Alice, "Mountain");
        var spell = casting.Place(casting.Alice, "Fireball", ZoneType.Hand);
        casting.Place(casting.Bob, "Grizzly Bears");

        using var activating = new TestGame();
        activating.SetTurn(activating.Alice);
        activating.Place(activating.Alice, "Mogg Fanatic");
        activating.Place(activating.Bob, "Llanowar Elves");

        var results = new List<string>();
        var selected = bool.TryParse(Environment.GetEnvironmentVariable("MAJIK_POLICY_ALLOCATION_CLIENT"), out var only)
            ? new[] { only } : new[] { false, true };

        foreach (var client in selected)
        {
            IPlayerAgent NewBot(Player self) => client
                ? BotSeat.Create(self, new BotConfig("Burn", RandomSeed: 0))
                : new HeuristicBotAgent();

            var bot = NewBot(targeting.Alice);
            var players = new object[] { targeting.Bob };
            var coldRequest = new TargetRequest("target player", 1, 1, players);
            var cold = await AllocationMeasurement.ObserveProcessBytesAsync(() => bot.ChooseTargetsAsync(targetContext, coldRequest));
            results.Add($"{client} cold target {cold}");

            foreach (var count in new[] { 0, 1, 100 })
            {
                var targets = count == 100 ? crowded : players.Take(count).ToArray();
                var request = new TargetRequest("any target", 1, 1, targets);
                Record($"target {count}", () => { _ = bot.ChooseTargetsAsync(targetContext, request).GetAwaiter().GetResult(); });
            }

            var castContext = casting.Context();
            var castBot = NewBot(casting.Alice);
            Record("X", () => { _ = castBot.ChooseXAsync(castContext, spell).GetAwaiter().GetResult(); });
            await RecordPriority("cast", casting);
            await RecordPriority("activation", activating);

            async Task RecordPriority(string label, TestGame game)
            {
                // Each seat answers once. Repeating the same question without
                // playing the action would leave a failed proposal in its memo.
                const int repeats = 4;
                var ctx = game.Context();
                var fresh = new IPlayerAgent[repeats];
                var action = (await NewBot(game.Alice).ChoosePriorityActionAsync(ctx)).GetType().Name;
                var priority = AllocationMeasurement.MeasureBytes(() =>
                {
                    foreach (var seat in fresh) _ = seat.ChoosePriorityActionAsync(ctx).GetAwaiter().GetResult();
                }, beforeEachPass: () =>
                {
                    for (var i = 0; i < fresh.Length; i++) fresh[i] = NewBot(game.Alice);
                });
                results.Add($"{client} priority {label} {action} {priority.RequireClean() / repeats}");
            }

            void Record(string label, Action decide)
            {
                const int repeats = 32;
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
