using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Simulation;

/// <summary>
/// The performance comparison of the fixed creature-damage spell (#6121, PR 5). It follows
/// <see cref="CombatDamageMeasurements"/>: one fixture, run on the commit before the item and on the commit under test with
/// the same Release runtime, reporting per game the median over three warm passes of the process CPU time and the bytes
/// allocated, with a fingerprint of every game's outcome so that a run that changed what a game does is not compared. No
/// timing is asserted. It runs only with <c>MAJIK_COMBAT_MEASURE=1</c>.
/// The spell workload casts "Bathe in Dragonfire" (4 damage to target creature) at one of 1, 16 or 64 creatures at two and four
/// seats, with no shield, one prevention shield on the target, and a shield with a damage doubler whose order the affected
/// controller chooses (CR 120.4b, 616.1). The bot games play decks of creatures and the spell.
/// </summary>
[Collection(nameof(SandboxMeasurements))]
public sealed class TargetedDamageMeasurements(ITestOutputHelper output)
{
    private const string Spell = "Bathe in Dragonfire";
    private const int Games = 20;
    private const int Passes = 3;

    // The process clock ticks about every 15 ms: a game of a few milliseconds is played this many times a pass so that a pass is
    // many ticks long.
    private const int SpellRepeats = 10;

    private sealed record Sample(string Outcome, string? Decisions, string? State);

    [Fact]
    [Trait("Category", "Measurement")]
    public async Task TargetedSpell_ReportsCpuAllocationsAndFingerprints()
    {
        if (Environment.GetEnvironmentVariable("MAJIK_COMBAT_MEASURE") != "1") return;
        using var process = Process.GetCurrentProcess();
        foreach (var seats in new[] { 2, 4 })
        foreach (var candidates in new[] { 1, 16, 64 })
        foreach (var mode in new[] { "none", "shield", "choice" })
            await Measure($"spell seats={seats} candidates={candidates} {mode}",
                (seed, fingerprint) => CastAt(seats, candidates, mode, seed, fingerprint), SpellRepeats);
        foreach (var seats in new[] { 2, 4 })
        {
            await Measure($"bot-games seats={seats} common-deck", (seed, fingerprint) => BotGame(seats, seed, withSpell: false, fingerprint), 1);
            await Measure($"bot-games seats={seats} bathe-deck", (seed, fingerprint) => BotGame(seats, seed, withSpell: true, fingerprint), 1);
        }

        async Task Measure(string name, Func<int, bool, Task<Sample>> play, int repeats)
        {
            for (var seed = 1; seed <= 4; seed++) await play(seed, false);
            var expected = new Sample[Games];
            for (var i = 0; i < Games; i++) expected[i] = await play(101 + i, true);
            var cpuMs = new double[Passes];
            var bytes = new long[Passes];
            for (var pass = 0; pass < Passes; pass++)
            {
                var cpu = process.TotalProcessorTime;
                var allocated = GC.GetTotalAllocatedBytes(precise: true);
                for (var repeat = 0; repeat < repeats; repeat++)
                    for (var i = 0; i < Games; i++) Assert.Equal(expected[i].Outcome, (await play(101 + i, false)).Outcome);
                bytes[pass] = (GC.GetTotalAllocatedBytes(precise: true) - allocated) / (Games * repeats);
                cpuMs[pass] = (process.TotalProcessorTime - cpu).TotalMilliseconds / (Games * repeats);
            }
            var outcome = Hash(string.Join('\n', expected.Select(s => s.Outcome)));
            var decisions = Hash(string.Join('\n', expected.Select(s => s.Decisions)));
            var state = Hash(string.Join('\n', expected.Select(s => s.State)));
            var turns = name.StartsWith("bot-games", StringComparison.Ordinal)
                ? expected.Average(s => int.Parse(s.Outcome[..s.Outcome.IndexOf('/')], System.Globalization.CultureInfo.InvariantCulture)) : 0;
            output.WriteLine(FormattableString.Invariant(
                $"[DAMAGE-MEASURE] {name} n={Games} turns={turns:F1} cpuMs={Median(cpuMs):F3} (passes {string.Join("/", cpuMs.Select(c => c.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)))}) bytes={Median(bytes)} (passes {string.Join("/", bytes)}) outcome={outcome} decisions={decisions} state={state}"));
        }
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];

    private static double Median(double[] values) => values.Order().ElementAt(values.Length / 2);

    private static long Median(long[] values) => values.Order().ElementAt(values.Length / 2);

    // Across engine versions the same sequence of cards can receive different generated IDs.
    // Canonicalize IDs by first appearance, preserving repeated references and decision order.
    private static string CanonicalizeIds(string text)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        return Regex.Replace(text, "#[0-9a-f]{6,32}\\b", match =>
        {
            if (!ids.TryGetValue(match.Value, out var id)) ids.Add(match.Value, id = ids.Count);
            return $"#{id}";
        }, RegexOptions.CultureInvariant);
    }

    private static DecisionLog? Watch(TestGame game, bool fingerprint)
    {
        if (!fingerprint) return null;
        var log = new DecisionLog();
        log.Attach(game.Game);
        return log;
    }

    private static Sample Result(TestGame game, string outcome, DecisionLog? decisions) =>
        decisions is null ? new(outcome, null, null) : new(outcome,
            CanonicalizeIds(string.Join('\n', decisions.Lines)),
            CanonicalizeIds(StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount)));

    /// <summary>One scripted game: the first seat casts the spell at the first of <paramref name="candidates"/> creatures of the
    /// second seat, and it resolves.</summary>
    private static async Task<Sample> CastAt(int seats, int candidates, string mode, int seed, bool fingerprint)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var game = new TestGame(carol: seats >= 3 ? new() : null, dave: seats >= 4 ? new() : null, seed: seed);
        var decisions = Watch(game, fingerprint);
        if (mode == "choice") game.Place(game.Alice, "Furnace of Rath");
        var walls = Enumerable.Range(0, candidates).Select(_ => (Permanent)game.Place(game.Bob, "Wall of Stone")).ToArray();
        var target = walls[0];
        if (mode != "none") game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(target, 2));
        if (mode == "choice") game.Script(game.Bob).QueueReplacementOrder(1);
        var hits = game.Record<DamageDealtEvent>();
        var card = game.Place(game.Alice, Spell, ZoneType.Hand);
        game.AddMana(game.Alice, "{2}{R}");

        if (!await game.CastAsync(game.Alice, card, target)) throw new InvalidOperationException($"{Spell} was not cast");
        await game.ResolveAsync();

        var result = $"{target.Zone}/{target.MarkedDamage}/{hits.Count}/{hits.Sum(h => h.Amount)}/{card.Zone}/"
            + string.Join(',', game.Players.Select(p => p.LifeTotal));
        return Result(game, result, decisions);
    }

    /// <summary>A seeded game of bots whose decks hold creatures, and the spell when <paramref name="withSpell"/>. Where the spell
    /// is not yet castable the bots never cast it. Report that workload separately from the unchanged common deck.</summary>
    private static async Task<Sample> BotGame(int seats, int seed, bool withSpell, bool fingerprint)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Mountain", 10), .. Enumerable.Repeat("Raging Goblin", withSpell ? 5 : 10),
            .. Enumerable.Repeat(Spell, withSpell ? 5 : 0)]);
        using var table = new TestGame(seat, seat, carol: seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            seed: seed, playersGame: true);
        var decisions = Watch(table, fingerprint);
        foreach (var player in table.Players) table.SetAgent(player, new HeuristicBotAgent());
        var outcome = await table.PlayFromStartAsync(turns: 60);
        return Result(table, $"{outcome.TurnsPlayed}/{outcome.Winner?.Name}", decisions);
    }
}
