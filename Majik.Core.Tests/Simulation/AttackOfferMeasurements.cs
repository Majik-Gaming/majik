using System.Diagnostics;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

[Collection(nameof(SandboxMeasurements))]
public sealed class AttackOfferMeasurements(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Measurement")]
    public void AttackOffersAndJudges_ReportArmyCost()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        using var process = Process.GetCurrentProcess();
        using var game = new TestGame(carol: new(), dave: new());
        var effects = game.Services.Effects;
        foreach (var player in game.Players)
            for (var i = 0; i < 20; i++) game.Place(player, i == 19 && player == game.Bob ? "Island" : "Forest");
        var attackers = Enumerable.Range(0, 64).Select(_ => (Permanent)game.Place(game.Alice, "Hill Giant")).ToArray();
        var plan = new CombatPlan([.. attackers.Select(c => new AttackerDeclaration(c, game.Bob))]);
        var request = new AttackRequest(game.Alice, attackers, game.Players, effects, game.Services.AttackRestrictions);
        var filter = !ObjectFilter.For(PlayerRef.DefendingPlayer, ObjectFilter.YouControlA(ObjectFilter.Is(CardSubtype.Island)));
        const int passes = 1_000;
        var ruled = new (double CpuMs, long Bytes)[5];
        var plain = new (double CpuMs, long Bytes)[5];
        foreach (var judge in new[] { false, true })
        {
            for (var trial = 0; trial < 10; trial++)
            {
                var first = trial % 2 == 0;
                var a = Measure(first, judge);
                var b = Measure(!first, judge);
                if (trial < 5) continue;
                ruled[trial - 5] = first ? a : b;
                plain[trial - 5] = first ? b : a;
            }
            Report(judge ? "judge" : "offer", "plain", plain);
            Report(judge ? "judge" : "offer", "ruled", ruled);
        }

        (double CpuMs, long Bytes) Measure(bool withRules, bool judge)
        {
            var rules = withRules
                ? attackers.Select(c => RuleEffects.ForbidsAttackThisTurn(c, AttackedKinds.Any, filter)).ToArray()
                : [];
            foreach (var rule in rules) effects.Register(rule);
            var cpu = process.TotalProcessorTime;
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < passes; i++)
            {
                if (judge)
                {
                    if (request.Check(plan) is { } refusal) throw new InvalidOperationException(refusal);
                }
                else
                {
                    var defenders = request.Defenders;
                    foreach (var attacker in request.Eligible)
                        if (request.DefendersFor(attacker, defenders).Count != (withRules ? 1 : 3))
                            throw new InvalidOperationException("Unexpected attack offer.");
                }
            }
            var result = ((process.TotalProcessorTime - cpu).TotalMilliseconds,
                (GC.GetAllocatedBytesForCurrentThread() - bytes) / passes);
            foreach (var rule in rules) effects.Unregister(rule);
            return result;
        }

        void Report(string question, string kind, (double CpuMs, long Bytes)[] samples) =>
            output.WriteLine(FormattableString.Invariant(
                $"[ATTACK-MEASURE] {question} {kind} n={passes} cpuMs={samples.Select(s => s.CpuMs).Order().ElementAt(2):F2} bytes={samples.Min(s => s.Bytes)}"));
    }
}
