using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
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
    public async Task StateCheckBotGames_ReportCpuAllocationsAndFingerprints()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_SBA_MEASURE") != "1") return;
        foreach (var seats in new[] { 2, 4 })
        {
            await Measure($"SBA seats={seats}", (seed, fingerprint) => Play(seats, seed, "ordinary", 0, 0, fingerprint));
            for (var seed = 101; seed <= 120; seed++)
            {
                var sample = await Play(seats, seed, "ordinary", 0, 0, true);
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sample.Fingerprint!)))[..16];
                output.WriteLine($"[SBA-SEED] {seats}/{seed} {hash} steps={sample.Steps} rounds={sample.Rounds}");
            }
        }
    }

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
        const int games = 20;
        for (var pass = 0; pass < 5; pass++)
            for (var i = 0; i < games; i++) await play(101 + i, false);
        var expected = new Sample[games];
        for (var i = 0; i < games; i++) expected[i] = await play(101 + i, true);
        var samples = games * repeats;
        var warm = new (double Cpu, long Bytes)[10];
        var batch = samples / warm.Length;
        for (var pass = 0; pass < warm.Length; pass++)
        {
            var cpu = process.TotalProcessorTime;
            var bytes = GC.GetTotalAllocatedBytes(precise: true);
            for (var i = 0; i < batch; i++) await play(101 + (pass * batch + i) % games, false);
            warm[pass] = ((process.TotalProcessorTime - cpu).TotalMilliseconds / batch,
                GC.GetTotalAllocatedBytes(precise: true) - bytes);
        }
        var ordered = warm.Select(pass => pass.Cpu).Order().ToArray();
        var allocated = warm.Sum(pass => pass.Bytes);
        for (var i = 0; i < games; i++) Assert.Equal(expected[i], await play(101 + i, true));
        var fingerprint = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(string.Join('\n', expected.Select(s => s.Fingerprint)))))[..16];
        output.WriteLine(FormattableString.Invariant(
            $"[COMBAT-MEASURE] {name} n={samples} cpuMs={(ordered[4] + ordered[5]) / 2:F4} range={ordered[0]:F4}..{ordered[^1]:F4} bytes={allocated / samples} totalBytes={allocated} steps={expected.Sum(s => s.Steps)} rounds={expected.Sum(s => s.Rounds)} fingerprint={fingerprint}"));
    }

    [Fact]
    [Trait("Category", "Measurement")]
    public void BlockingRestrictions_ReportBoardCostAgainstPremarkedControls()
    {
        var pressure = Environment.GetEnvironmentVariable("MAJIK_ALLOCATION_PRESSURE") == "1";
        if (!pressure && Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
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
            if (pressure)
            {
                CheckAllocation(printed, marked);
                continue;
            }
            Measure(printed);
            Measure(marked);

            var printedSamples = new double[3];
            var markedSamples = new double[3];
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
            var printedCpu = printedSamples.Order().ElementAt(1);
            var markedCpu = markedSamples.Order().ElementAt(1);
            var (markedBytes, printedBytes) = CheckAllocation(printed, marked);
            output.WriteLine(FormattableString.Invariant(
                $"[COMBAT-MEASURE] block board {size}x64 n={passes} printed={printedCpu:F2}ms marked={markedCpu:F2}ms bytes/offer={printedBytes}/{markedBytes}"));
        }

        (long Marked, long Printed) CheckAllocation(Permanent[] printed, Permanent[] marked)
        {
            var (markedSamples, printedSamples) = AllocationMeasurement.MeasurePairedBytes(
                () => _ = new BlockBoard(marked, blockers, effects, null),
                () => _ = new BlockBoard(printed, blockers, effects, null));
            var markedBytes = markedSamples.ForGrowthBaseline("The board of premarked creatures.");
            var printedBytes = printedSamples.AtMost(markedBytes, "The board of printed restrictions.");
            return (markedBytes, printedBytes);
        }

        double Measure(Permanent[] army)
        {
            var cpu = process.TotalProcessorTime;
            for (var pass = 0; pass < passes; pass++) _ = new BlockBoard(army, blockers, effects, null);
            return (process.TotalProcessorTime - cpu).TotalMilliseconds;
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

    /// <summary>CR 509.1c: a fresh block board's judge, with its maximum and default, then a check and a repair of
    /// blocking with everything on the first attacker, and reading them again. The same test runs on main.</summary>
    [Fact]
    [Trait("Category", "Measurement")]
    public void BlockRequirements_ReportSearchCost()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        using var process = Process.GetCurrentProcess();
        foreach (var (name, attackerCount, blockerCount, lures, menaced, passes) in new[]
        {
            ("no requirements 8x8, two menace", 8, 8, 0, 2, 4_000),
            ("no requirements 16x16", 16, 16, 0, 0, 2_000),
            ("one lure 8x8", 8, 8, 1, 0, 4_000),
            ("twenty lures 20x20, three menace", 20, 20, 20, 3, 500),
            ("thirty lures 30x30, ten menace", 30, 30, 30, 10, 200),
            ("ten menace lures of 30x30, one blocks each", 30, 30, -10, 10, 200),
            ("24 creatures", 11, 13, 11, 8, 500),
        })
        {
            using var game = new TestGame();
            var effects = game.Services.Effects;
            var attackers = Enumerable.Range(0, attackerCount)
                .Select(i => (Permanent)game.Place(game.Alice, new Creature($"A{i}", "{1}", 2, 2))).ToArray();
            var blockers = Enumerable.Range(0, blockerCount)
                .Select(i => (Permanent)game.Place(game.Bob, new Creature($"B{i}", "{1}", 2, 2))).ToArray();
            Func<Permanent, Permanent, bool>? taxed = null;
            foreach (var attacker in attackers.Take(Math.Abs(lures)))
                attacker.AddAbility(new KeywordAbility("MustBeBlockedByAllAble", attacker, game.Alice));
            if (name == "24 creatures")
            {
                int[][] free = [[0, 1, 2], [0, 3, 4], [1, 5, 6]];
                foreach (var attacker in attackers.Take(3))
                    attacker.AddAbility(new KeywordAbility("CantBeBlockedExceptByMinBlockers", attacker, game.Alice, arg: 3));
                foreach (var attacker in attackers.Skip(3))
                    attacker.AddAbility(new KeywordAbility("Menace", attacker, game.Alice));
                taxed = (b, a) => Array.IndexOf(attackers, a) is var at && Array.IndexOf(blockers, b) is var by
                    && (at < 3 ? !free[at].Contains(by) : by is not (2 or 7));
            }
            else
            {
                foreach (var attacker in attackers.Take(menaced))
                    attacker.AddAbility(new KeywordAbility("Menace", attacker, game.Alice));
                if (lures < 0)
                {
                    effects.Register(RuleEffects.AdditionalBlocksThisTurn(blockers[0], 1));
                    effects.Register(RuleEffects.BlockEachAttackerThisTurn(blockers[0]));
                }
            }
            var everyone = new BlockPlan(blockers.Select(b => new BlockerDeclaration(b, attackers[0])).ToArray());
            var lone = new BlockPlan([new(blockers[0], attackers[0])]);

            var obeyed = 0;
            void Judge()
            {
                var board = new BlockBoard(attackers, blockers, effects, taxed);
                obeyed = board.Maximum;
                _ = board.Check(everyone);
                _ = board.Repair(lone);
            }

            for (var pass = 0; pass < passes / 4; pass++) Judge();
            var samples = new (double CpuMs, long Bytes)[5];
            for (var trial = 0; trial < samples.Length; trial++)
            {
                var cpu = process.TotalProcessorTime;
                var bytes = GC.GetAllocatedBytesForCurrentThread();
                for (var pass = 0; pass < passes; pass++) Judge();
                samples[trial] = ((process.TotalProcessorTime - cpu).TotalMilliseconds / passes,
                    (GC.GetAllocatedBytesForCurrentThread() - bytes) / passes);
            }

            var cached = new BlockBoard(attackers, blockers, effects, taxed);
            _ = cached.Maximum;
            var reread = GC.GetAllocatedBytesForCurrentThread();
            for (var pass = 0; pass < passes; pass++) { _ = cached.Maximum; _ = cached.Default; }
            reread = GC.GetAllocatedBytesForCurrentThread() - reread;

            var ordered = samples.Select(s => s.CpuMs).Order().ToArray();
            output.WriteLine(FormattableString.Invariant(
                $"[COMBAT-MEASURE] search '{name}' obeyed={obeyed} cpuMs={ordered[2]:F4} range={ordered[0]:F4}..{ordered[4]:F4} bytes={samples.Min(s => s.Bytes)} rereadBytes={reread}"));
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
            CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects), game.Players,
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
