using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

[Collection(nameof(SandboxMeasurements))]
public sealed class CombatDamageMeasurements(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Measurement")]
    public async Task SeededBotGamesAndArmySizes_ReportCpuAllocationsAndRounds()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        using var process = Process.GetCurrentProcess();
        foreach (var seats in new[] { 2, 4 })
        {
            await Measure($"burn seats={seats}", (seed, fingerprint) => Play(seats, seed, "burn", 0, 0, fingerprint));
            await Measure($"ordinary seats={seats}", (seed, fingerprint) => Play(seats, seed, "ordinary", 0, 0, fingerprint));
            await Measure($"split seats={seats}", (seed, fingerprint) => Play(seats, seed, "split", 0, 0, fingerprint));
        }
        foreach (var army in new[] { 1, 16, 64 })
        foreach (var strikers in new[] { 0, 1, army }.Distinct())
            await Measure($"army={army} strikers={strikers}",
                (seed, fingerprint) => Play(2, seed, "army", army, strikers, fingerprint));

        async Task Measure(string name, Func<int, bool, Task<Sample>> play)
        {
            for (var seed = 1; seed <= 4; seed++) await play(seed, false);
            const int games = 20;
            var expected = new Sample[games];
            for (var i = 0; i < games; i++) expected[i] = await play(101 + i, true);
            var cpu = process.TotalProcessorTime;
            var bytes = GC.GetTotalAllocatedBytes(precise: true);
            for (var i = 0; i < games; i++) await play(101 + i, false);
            var allocated = (GC.GetTotalAllocatedBytes(precise: true) - bytes) / games;
            var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds / games;
            for (var i = 0; i < games; i++) Assert.Equal(expected[i], await play(101 + i, true));
            var fingerprint = Convert.ToHexString(SHA256.HashData(
                Encoding.UTF8.GetBytes(string.Join('\n', expected.Select(s => s.Fingerprint)))))[..16];
            output.WriteLine(FormattableString.Invariant(
                $"[COMBAT-MEASURE] {name} n={games} cpuMs={cpuMs:F4} bytes={allocated} steps={expected.Sum(s => s.Steps)} rounds={expected.Sum(s => s.Rounds)} fingerprint={fingerprint}"));
        }
    }

    private sealed record Sample(string? Fingerprint, int Steps, int Rounds);

    private static async Task<Sample> Play(int seats, int seed, string mode, int army, int strikers, bool fingerprint)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var spell = mode switch { "ordinary" => "Grizzly Bears", "split" => "Fencing Ace", _ => "Lightning Bolt" };
        var land = mode switch { "ordinary" => "Forest", "split" => "Plains", _ => "Mountain" };
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat(land, 12), .. Enumerable.Repeat(spell, 4)]);
        using var table = new TestGame(seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            bob: army == 0 ? seat : seat with { Life = 200 }, seed: seed, playersGame: true);
        var step = StepStateType.Untap;
        var steps = 0;
        var rounds = 0;
        table.Services.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            step = e.StepType;
            if (step == StepStateType.CombatDamage) steps++;
        });
        table.Services.EventBus.Subscribe<AllPlayersPassedEvent>(_ =>
        {
            if (step == StepStateType.CombatDamage && table.Services.Stack.Count == 0) rounds++;
        });

        string result;
        if (army == 0)
        {
            foreach (var player in table.Players) table.SetAgent(player, new HeuristicBotAgent());
            var outcome = await table.PlayFromStartAsync(turns: 60);
            result = $"{outcome.TurnsPlayed}/{outcome.Winner?.Name}";
        }
        else
        {
            var attackers = new AttackerDeclaration[army];
            for (var i = 0; i < army; i++)
            {
                var card = table.Place(table.Alice, new Creature("Attacker", "{1}", 1, 1));
                if (i < strikers) card.AddAbility(new KeywordAbility("Double strike", card, table.Alice));
                attackers[i] = new(card, table.Bob);
            }
            table.Script(table.Alice).QueueAttackers(new CombatPlan(attackers));
            await table.RunTurnAsync(table.Alice);
            result = table.Bob.LifeTotal.ToString();
        }

        return new(fingerprint ? $"{result}\n{StateFingerprint.Of(table.Players, table.Services.Stack,
            table.Services.Triggers.PendingCount, includeStackIdentity: true)}" : null, steps, rounds);
    }
}
