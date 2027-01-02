using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using FluentAssertions;
using Majik.Bot.Tests.FullGameGate;
using Majik.Core.Api;
using Majik.Core.Rules;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests.BotPlay;

/// <summary>
/// Full bot games over every playable card, in decks generated from the pool
/// (<see cref="DeckGenerator"/>). Opt-in: both tests return at once unless their variable is set;
/// <c>tools/bot-play.sh</c> sets them, and <c>.github/workflows/bot-play.yml</c> runs it weekly.
///
/// <para><c>MAJIK_BOTPLAY=1</c> plays one cycle. <c>MAJIK_BOTPLAY_SEED</c> (default 1) is
/// the cycle seed, <c>MAJIK_BOTPLAY_GAMES</c> (8) the games each deck plays,
/// <c>MAJIK_BOTPLAY_MINUTES</c> (75) the time after which no further game starts,
/// <c>MAJIK_BOTPLAY_OUT</c> the directory of the report and case files, <c>MAJIK_GATE_SHARDS</c> the
/// games played at once. <c>MAJIK_BOTPLAY_ROUNDS</c> (3): a round after the first deals the cards
/// not yet cast or played into new decks. The report directory also gets <c>coverage.json</c>
/// (<see cref="CoverageReport"/>).</para>
///
/// <para><c>MAJIK_BOTPLAY_CASE</c> names a case file to play again.</para>
/// </summary>
[Trait("Category", "BotPlay")]
[Trait("NotAGuard", "opt-in bot games over the card pool")]
[Collection(HandlerHookCollection.Name)]
public sealed class BotPlayTests(ITestOutputHelper output)
{
    private static string? Env(string name) => Environment.GetEnvironmentVariable(name);

    private static int Number(string name, int otherwise) =>
        Env(name) is { Length: > 0 } text ? int.Parse(text, CultureInfo.InvariantCulture) : otherwise;

    private static string Commit => typeof(GameFacade).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    [Fact]
    [ExpectsContainedFault]
    public async Task ACycle_PlaysEveryGameWithNoNewFinding()
    {
        if (Env("MAJIK_BOTPLAY") != "1") return;
        // The budget is a limit of the run itself, not of a test's verdict on speed: a run out of time
        // says what it did not play instead of being killed by its job.
        var clock = TimeProvider.System;
        var start = clock.GetTimestamp();
        TimeSpan Elapsed() => clock.GetElapsedTime(start);
        var seed = Number("MAJIK_BOTPLAY_SEED", 1);
        var gamesPerDeck = Number("MAJIK_BOTPLAY_GAMES", 8);
        var parallel = Number("MAJIK_GATE_SHARDS", Environment.ProcessorCount);
        var budget = TimeSpan.FromMinutes(Number("MAJIK_BOTPLAY_MINUTES", 75));
        var out_ = Env("MAJIK_BOTPLAY_OUT") ?? "bot-play";

        var cards = EmbeddedCardRepository.Shared;
        var pool = DeckGenerator.PlayablePool(cards);
        var decks = DeckGenerator.Generate(pool, cards, seed);
        var generated = Elapsed();
        var rounds = Number("MAJIK_BOTPLAY_ROUNDS", 3);

        var table = new Dictionary<string, CardCoverage>(StringComparer.Ordinal);
        var played = new List<(BotPlayGame Game, GateGameResult Result)>();
        var notPlayed = new List<BotPlayGame>();
        var perRound = new List<string>();
        var next = decks;
        for (var round = 1; round <= rounds; round++)
        {
            var games = BotPlayRunner.Schedule(next, unchecked(seed + (round - 1) * 104729), gamesPerDeck,
                firstIndex: played.Count + notPlayed.Count);
            var of = await BotPlayRunner.RunAsync(games, parallel, () => Elapsed() > budget);
            foreach (var (_, result) in of.Played) result.Coverage!.AddTo(table);
            played.AddRange(of.Played);
            notPlayed.AddRange(of.NotPlayed);

            // Only the dealt cards of the pool: the filler basics are no card under test.
            var left = decks.Dealt.Where(n => table.GetValueOrDefault(n) is not { Played: > 0 }).ToHashSet(StringComparer.Ordinal);
            perRound.Add($"round {round}: {of.Played.Count} games, {decks.Dealt.Count - left.Count} cards cast or played so far");
            if (round == rounds || left.Count == 0 || of.NotPlayed.Count > 0) break;
            next = DeckGenerator.Generate(pool, cards, unchecked(seed + round * 15485863), wanted: left)
                .Named($"R{round + 1}-");
        }
        var run = new BotPlayRun(played, notPlayed);

        var process = Process.GetCurrentProcess();
        var seconds = run.Played.Select(p => p.Result.Elapsed.TotalSeconds).Order().ToList();
        string Percentile(int p) => seconds.Count == 0 ? "-" : seconds[Math.Min(seconds.Count - 1, seconds.Count * p / 100)].ToString("F1", CultureInfo.InvariantCulture);
        string Times(int seats) => string.Join(", ", run.Played.Where(p => p.Game.Decks.Count == seats).Select(p => p.Result.Elapsed.TotalSeconds)
            .Order().ToList() is { Count: > 0 } t
                ? [$"{t.Count} games", $"median {t[t.Count / 2]:F1} s", $"mean {t.Average():F1} s", $"max {t[^1]:F1} s",
                    $"median {run.Played.Where(p => p.Game.Decks.Count == seats).Select(p => p.Result.Turns).Order().ElementAt(t.Count / 2)} turns"]
                : ["no games"]);
        string[] header =
        [
            $"commit {Commit}, cycle seed {seed}, {gamesPerDeck} games a deck, {parallel} at once",
            $"playable pool: {pool.Count} cards",
            $"four seats: {Times(4)}; two seats: {Times(2)}; all p95 {Percentile(95)} s",
            .. perRound,
            $"round 1 decks generated in {generated.TotalSeconds:F1} s; wall {Elapsed().TotalSeconds:F0} s, CPU {process.TotalProcessorTime.TotalSeconds:F0} s, peak memory {process.PeakWorkingSet64 / (1024 * 1024)} MB",
        ];

        var known = ExceptionList.Texts(BotPlayReport.KnownFile);
        var findings = BotPlayReport.Findings(run, known);
        var coverage = CoverageReport.Of(table, cards);
        var report = BotPlayReport.Markdown(decks, run, findings, known, header) + coverage.Markdown();

        Directory.CreateDirectory(out_);
        File.WriteAllText(Path.Combine(out_, $"report.md"), report);
        File.WriteAllText(Path.Combine(out_, "coverage.json"), coverage.Serialize());
        var byIndex = run.Played.ToDictionary(p => p.Game.Index);
        foreach (var number in findings.SelectMany(f => f.Cases).Distinct())
        {
            var (game, result) = byIndex[number];
            File.WriteAllText(Path.Combine(out_, $"case-{game.Index}.json"), BotPlayReport.CaseOf(game, result, Commit).Serialize());
        }
        output.WriteLine(report);

        BotPlayReport.Verdict(decks, run, findings).Should().BeEmpty();
    }

    [Fact]
    [ExpectsContainedFault]
    public async Task ACaseFile_PlaysAgainAsRecorded()
    {
        if (Env("MAJIK_BOTPLAY_CASE") is not { Length: > 0 } path) return;
        var recorded = BotPlayCase.Read(File.ReadAllText(path));
        using var faults = FullGameGateRunner.CaptureHandlerFaults();

        var result = await BotPlayRunner.PlayAsync(recorded.Game, recorded.Game.MaxTurns);
        var replayed = BotPlayReport.CaseOf(recorded.Game, result, Commit);

        output.WriteLine($"recorded at {recorded.Commit}, played at {Commit}: {recorded.Game}");
        output.WriteLine($"turn {replayed.Turn} (recorded {recorded.Turn}), {replayed.Events} events (recorded {recorded.Events})");
        if (result.Growth is { } growth)
            output.WriteLine($"  {growth.Outcome} at turn {growth.Turn}, event {growth.Events} ({growth.Permanents} permanents)");
        foreach (var (_, signature, detail) in BotPlayReport.Failures(recorded.Game, result))
            output.WriteLine($"  {signature}: {detail}");
        if (Env("MAJIK_BOTPLAY_REQUIRE_CLEAN") == "1")
        {
            replayed.Signatures.Should().BeEmpty();
            return;
        }
        replayed.Signatures.Should().BeEquivalentTo(recorded.Signatures);
        (replayed.Turn, replayed.Events).Should().Be((recorded.Turn, recorded.Events));
    }
}
