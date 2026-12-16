using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

[Collection(nameof(SandboxMeasurements))]
public sealed class AttachedRestrictionMeasurements(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "Measurement")]
    public void WarmOffersPairsAndJudges()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        using var process = Process.GetCurrentProcess();
        const int offers = 1_000;
        const int samples = 10;
        const int passes = offers / samples;
        foreach (var size in new[] { 1, 16, 64 })
        foreach (var layout in new[] { "empty", "global", "attached", "mixed", "unrelated" })
        {
            using var game = new TestGame();
            var effects = game.Services.Effects;
            var attackers = Enumerable.Range(0, size)
                .Select(_ => (Permanent)game.Place(game.Alice, "Hill Giant")).ToArray();
            var blockers = Enumerable.Range(0, 64)
                .Select(i => (Permanent)game.Place(game.Bob, i % 2 == 0 ? "Wall of Omens" : "Grizzly Bears")).ToArray();
            if (layout is "global" or "mixed")
                RuleEffects.CantBeBlockedBy(Selector.Permanents(ObjectFilter.Is(CardType.Creature)), ObjectFilter.Is(ManaColor.Green))
                    .Materialize(new FrameBuildContext((Permanent)game.Place(game.Alice, "Mountain"), 0, effects));
            if (layout is "attached" or "mixed" or "unrelated")
                foreach (var attacker in attackers)
                {
                    // CR 509.1b: use the same pair rule data on the merged base, which has no Invisibility definition.
                    var aura = game.Place(game.Alice, new Enchantment("Measurement Aura", "{U}", subtypes: [CardSubtype.Aura]));
                    aura.AttachTo(attacker);
                    RuleEffects.CantBeBlockedExceptBy(Selector.AttachedToMatching(ObjectFilter.Is(CardType.Creature)),
                        ObjectFilter.Is(CardSubtype.Wall)).Materialize(new FrameBuildContext(aura, 0, effects));
                }
            if (layout == "unrelated")
                for (var i = 0; i < 200; i++) effects.Register(AbilityEffects.Grant(attackers[i % size], "Vigilance"));

            var board = new BlockBoard(attackers, blockers, effects, null);
            var proposal = new BlockPlan([new(blockers[1], attackers[0])]);
            Assert.Equal(layout == "empty" ? 64 : 32, board.Options.Count);
            Assert.All(board.Options, option => Assert.Equal(size, option.Attackers.Count));
            if (layout != "empty") Assert.All(board.Options, option => Assert.Equal("Wall of Omens", option.Blocker.Name));
            var offered = string.Join('\n', board.Options.Select(option => $"{Array.IndexOf(blockers, option.Blocker)}:"
                + string.Join(',', option.Attackers.Select(attacker => Array.IndexOf(attackers, attacker)))));
            var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(offered)))[..16];

            Measure("offer", () => _ = new BlockBoard(attackers, blockers, effects, null));
            Measure("pairs", () =>
            {
                foreach (var attacker in attackers)
                foreach (var blocker in blockers) _ = BlockLegality.CanBlock(blocker, attacker, effects);
            });
            Measure("judge", () =>
            {
                _ = board.Check(proposal);
                _ = board.Repair(proposal);
            });

            void Measure(string operation, Action read)
            {
                for (var warm = 0; warm < 5 * passes; warm++) read();
                var results = new (double Cpu, long Bytes)[samples];
                for (var trial = 0; trial < results.Length; trial++)
                {
                    var clock = process.TotalProcessorTime;
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    for (var pass = 0; pass < passes; pass++) read();
                    results[trial] = ((process.TotalProcessorTime - clock).TotalMilliseconds,
                        GC.GetAllocatedBytesForCurrentThread() - before);
                }
                var cpu = results.Select(result => result.Cpu).Order().ToArray();
                var bytes = results.Select(result => result.Bytes).Order().ToArray();
                output.WriteLine(FormattableString.Invariant(
                    $"[ATTACH-MEASURE] {size}x64 {layout} {operation} n={offers} batch={passes} cpuMs={(cpu[4] + cpu[5]) / 2:F2} range={cpu[0]:F2}..{cpu[^1]:F2} bytes={bytes[4]} fingerprint={fingerprint}"));
            }
        }
    }
}
