using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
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
    }

    [Fact]
    [Trait("Category", "Measurement")]
    public async Task FiftyBlockPairsWithTwoHundredRegistrations_ReportCpuAndAllocations()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        await Measure("blocks=50x50 registrations=200",
            (seed, fingerprint) => Play(2, seed, "block scale", 50, 0, fingerprint), repeats: 24);
    }

    private async Task Measure(string name, Func<int, bool, Task<Sample>> play, int repeats = 1)
    {
        using var process = Process.GetCurrentProcess();
        for (var seed = 1; seed <= 4; seed++) await play(seed, false);
        const int games = 20;
        var expected = new Sample[games];
        for (var i = 0; i < games; i++) expected[i] = await play(101 + i, true);
        var cpu = process.TotalProcessorTime;
        var bytes = GC.GetTotalAllocatedBytes(precise: true);
        // The scale case needs several seconds of CPU so one Windows clock tick does
        // not exceed the performance budget. Measure the same verified seeds each time.
        for (var repeat = 0; repeat < repeats; repeat++)
            for (var i = 0; i < games; i++)
                await play(101 + i, false);
        var samples = games * repeats;
        var allocated = (GC.GetTotalAllocatedBytes(precise: true) - bytes) / samples;
        var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds / samples;
        for (var i = 0; i < games; i++) Assert.Equal(expected[i], await play(101 + i, true));
        var fingerprint = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(string.Join('\n', expected.Select(s => s.Fingerprint)))))[..16];
        output.WriteLine(FormattableString.Invariant(
            $"[COMBAT-MEASURE] {name} n={samples} cpuMs={cpuMs:F4} bytes={allocated} steps={expected.Sum(s => s.Steps)} rounds={expected.Sum(s => s.Rounds)} fingerprint={fingerprint}"));
    }

    [Fact]
    [Trait("Category", "Measurement")]
    public void BlockingRestrictions_ReportBoardCostAgainstPremarkedControls()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        using var process = Process.GetCurrentProcess();
        using var game = new TestGame();
        var effects = game.Services.Effects;
        const int passes = 1_000;
        var attackers = Enumerable.Range(0, 64).Select(i => i % 2 == 0
            ? (Permanent)game.Place(game.Alice, "Slither Blade")
            : (Permanent)game.Place(game.Alice, "Welkin Tern")).ToArray();
        var controls = attackers.Select(attacker =>
        {
            var control = new Creature(attacker.Name, attacker.ManaCost, attacker.GetEffectivePower(), attacker.GetEffectiveToughness(),
                subtypes: attacker.GetEffectiveSubtypes());
            foreach (var marker in attacker.Abilities.OfType<KeywordAbility>())
                control.AddAbility(new KeywordAbility(marker.Keyword, control, game.Alice, arg: marker.Arg));
            return game.Place(game.Alice, (Permanent)control);
        }).ToArray();
        var blockers = Enumerable.Range(0, 64)
            .Select(_ => (Permanent)game.Place(game.Bob, "Cloud Elemental")).ToArray();

        foreach (var size in new[] { 1, 16, 64 })
        {
            var printed = attackers[..size];
            var marked = controls[..size];
            var first = new BlockBoard(printed, blockers, effects, null);
            var second = new BlockBoard(marked, blockers, effects, null);
            Assert.Equal(second.Options.Select(o => o.Attackers.Select(a => a.Name)),
                first.Options.Select(o => o.Attackers.Select(a => a.Name)));
            Measure(printed);
            Measure(marked);

            var printedSamples = new (double CpuMs, long Bytes)[3];
            var markedSamples = new (double CpuMs, long Bytes)[3];
            for (var trial = 0; trial < printedSamples.Length; trial++)
            {
                if (trial % 2 == 0)
                {
                    printedSamples[trial] = Measure(printed);
                    markedSamples[trial] = Measure(marked);
                }
                else
                {
                    markedSamples[trial] = Measure(marked);
                    printedSamples[trial] = Measure(printed);
                }
            }
            var printedCpu = printedSamples.Select(s => s.CpuMs).Order().ElementAt(1);
            var markedCpu = markedSamples.Select(s => s.CpuMs).Order().ElementAt(1);
            // A sample may include incidental runtime allocation. Compare the steady-state floor.
            var printedBytes = printedSamples.Min(s => s.Bytes);
            var markedBytes = markedSamples.Min(s => s.Bytes);
            output.WriteLine(FormattableString.Invariant(
                $"[COMBAT-MEASURE] block board {size}x64 n={passes} printed={printedCpu:F2}ms marked={markedCpu:F2}ms bytes={printedBytes}/{markedBytes}"));
            Assert.Equal(markedBytes, printedBytes);
        }

        (double CpuMs, long Bytes) Measure(Permanent[] army)
        {
            var cpu = process.TotalProcessorTime;
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            for (var pass = 0; pass < passes; pass++) _ = new BlockBoard(army, blockers, effects, null);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            return ((process.TotalProcessorTime - cpu).TotalMilliseconds, allocated);
        }
    }

    /// <summary>CR 509.1b — every attacker carries a pair rule ("can't be blocked by creatures with power 2 or less"), and half
    /// the blockers are refused by it: the cost of the offer against attackers of the same size with no rule, on the branch and
    /// on <c>main</c> (the same test runs on both).</summary>
    [Fact]
    [Trait("Category", "Measurement")]
    public void PairRestrictions_ReportBoardCostAgainstUnrestrictedControls()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        using var process = Process.GetCurrentProcess();
        using var game = new TestGame();
        var effects = game.Services.Effects;
        const int passes = 1_000;
        var ruled = Enumerable.Range(0, 64).Select(_ => (Permanent)game.Place(game.Alice, "Steel Leaf Champion")).ToArray();
        var plain = ruled.Select(attacker => game.Place(game.Alice,
            (Permanent)new Creature("Plain Champion", attacker.ManaCost, attacker.GetEffectivePower(), attacker.GetEffectiveToughness(),
                subtypes: attacker.GetEffectiveSubtypes()))).ToArray();
        var blockers = Enumerable.Range(0, 64)
            .Select(i => (Permanent)game.Place(game.Bob, i % 2 == 0 ? "Hill Giant" : "Grizzly Bears")).ToArray();

        foreach (var size in new[] { 1, 16, 64 })
        {
            var withRule = ruled[..size];
            var without = plain[..size];
            var offered = new BlockBoard(withRule, blockers, effects, null);
            Assert.DoesNotContain(offered.Options, option => option.Blocker.Name == "Grizzly Bears");
            Measure(withRule);
            Measure(without);
            var ruledSamples = new (double CpuMs, long Bytes)[10];
            var plainSamples = new (double CpuMs, long Bytes)[10];
            for (var trial = 0; trial < ruledSamples.Length; trial++)
            {
                if (trial % 2 == 0) ruledSamples[trial] = Measure(withRule);
                plainSamples[trial] = Measure(without);
                if (trial % 2 != 0) ruledSamples[trial] = Measure(withRule);
            }
            output.WriteLine(FormattableString.Invariant(
                $"[COMBAT-MEASURE] pair rule board {size}x64 n={passes} ruled={MedianCpu(ruledSamples):F2}ms plain={MedianCpu(plainSamples):F2}ms bytes={ruledSamples.Min(s => s.Bytes)}/{plainSamples.Min(s => s.Bytes)}"));
        }

        static double MedianCpu((double CpuMs, long Bytes)[] samples)
        {
            var sorted = samples.Select(s => s.CpuMs).Order().ToArray();
            return (sorted[4] + sorted[5]) / 2;
        }

        (double CpuMs, long Bytes) Measure(Permanent[] army)
        {
            var cpu = process.TotalProcessorTime;
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            for (var pass = 0; pass < passes; pass++) _ = new BlockBoard(army, blockers, effects, null);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            return ((process.TotalProcessorTime - cpu).TotalMilliseconds, allocated);
        }
    }

    [Fact]
    [Trait("Category", "Measurement")]
    public void AttackRequirements_ReportCheckAndRepairAgainstPremarkedControls()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        using var process = Process.GetCurrentProcess();
        foreach (var size in new[] { 1, 16, 64 })
        foreach (var defenders in new[] { 1, 3 })
        foreach (var taxed in new[] { false, true })
        {
            using var printed = Position(size, defenders, taxed, premarked: false);
            using var control = Position(size, defenders, taxed, premarked: true);
            var actual = Request(printed);
            var expected = Request(control);
            Assert.Equal(expected.RequirementsToObey, actual.RequirementsToObey);
            Assert.Equal(taxed ? 0 : size, actual.RequirementsToObey);
            Warm(printed, actual);
            Warm(control, expected);
            output.WriteLine($"[ATTACK-MEASURE] attackers={size} defenders={defenders} taxed={taxed} "
                + $"printed {Measure(printed, actual)} control {Measure(control, expected)}");
        }

        static void CheckRepair(AttackRequest request)
        {
            var repair = request.Repair(CombatPlan.None);
            if (request.Check(repair) is { } problem) throw new InvalidOperationException(problem);
            if ((request.Check(CombatPlan.None) is null) != (repair.Attackers.Count == 0))
                throw new InvalidOperationException("The empty and repaired declarations disagree.");
            if (repair.Attackers.Count == 0) return;
            for (var i = 0; i < request.Eligible.Count; i++)
                if (repair.Attackers[i].Attacker != request.Eligible[i] || repair.Attackers[i].DefendingPlayerOrPlaneswalker != request.Players[1])
                    throw new InvalidOperationException("The repair changed an expected attacker or defender.");
        }

        static void Warm(TestGame game, AttackRequest request)
        {
            using var scope = game.Game.EnterScope();
            for (var i = 0; i < 256; i++) CheckRepair(request);
        }

        string Measure(TestGame game, AttackRequest request)
        {
            using var scope = game.Game.EnterScope();
            const int passes = 1000;
            var cpu = process.TotalProcessorTime;
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < passes; i++) CheckRepair(request);
            var allocated = (GC.GetAllocatedBytesForCurrentThread() - bytes) / passes;
            var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds / passes;
            return FormattableString.Invariant($"cpuMs={cpuMs:F4} bytes={allocated}");
        }

        static AttackRequest Request(TestGame game) => new(game.Alice,
            CombatDeclarationRules.EligibleAttackers(game.Alice, game.Services.Effects), game.Players,
            game.Services.Effects, game.Services.AttackRestrictions);

        static TestGame Position(int size, int defenders, bool taxed, bool premarked)
        {
            var seat = new TestSeat();
            var game = new TestGame(seat, carol: defenders == 3 ? seat : null, dave: defenders == 3 ? seat : null);
            for (var i = 0; i < size; i++)
            {
                var creature = premarked ? game.Place(game.Alice,
                        new Creature("Crazed Goblin", "{R}", 1, 1, subtypes: [CardSubtype.Goblin, CardSubtype.Warrior]))
                    : (Permanent)game.Place(game.Alice, "Crazed Goblin");
                if (premarked) creature.AddAbility(new KeywordAbility(CombatAbilities.AttacksEachCombat, creature, game.Alice));
                creature.ClearSummoningSickness();
            }
            if (taxed)
                foreach (var defender in game.Players.Skip(1))
                    game.Services.AttackRestrictions.Register(PayPerAttackerRestriction.FlatMana(defender, ManaCost.Parse("{1}")));
            return game;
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
            if (mode == "block scale")
            {
                var blocks = new BlockerDeclaration[army];
                for (var i = 0; i < army; i++)
                {
                    var blocker = table.Place(table.Bob, new Creature("Blocker", "{1}", 0, 2));
                    blocks[i] = new(blocker, attackers[i].Attacker);
                }
                table.Script(table.Bob).QueueBlockers(new BlockPlan(blocks));
                for (var i = 0; i < 200; i++)
                    table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(
                        attackers[i % army].Attacker, table.Alice,
                        new EventTriggerCondition<CreatureBlocksEvent>((_, _) => false), effects: []));
            }
            await table.RunTurnAsync(table.Alice);
            result = table.Bob.LifeTotal.ToString();
        }

        return new(fingerprint ? $"{result}\n{StateFingerprint.Of(table.Players, table.Services.Stack,
            table.Services.Triggers.PendingCount, includeStackIdentity: true)}" : null, steps, rounds);
    }
}
