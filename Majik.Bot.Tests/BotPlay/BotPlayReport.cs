using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Majik.Bot.Tests.FullGameGate;
using Majik.Bot.Tests.Invariants;

namespace Majik.Bot.Tests.BotPlay;

/// <summary>A failing game, with everything needed to play it again after the pool has changed.</summary>
public sealed record BotPlayCase(string Commit, BotPlayGame Game, int MaxTurns, int Turn, long Events,
    IReadOnlyList<string> Signatures)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    public static BotPlayCase Read(string text) => JsonSerializer.Deserialize<BotPlayCase>(text, Json)
        ?? throw new InvalidDataException("Empty case file.");
}

/// <summary>A card seen in a finding, and the number of the shortest game it was seen in.</summary>
public sealed record BotPlayCard(string Name, int Case);

/// <summary>One class of failure over the games of a run.</summary>
/// <param name="Known">The item of <c>bot-play-known.tsv</c> that tracks it; null for a new one.</param>
/// <param name="Cases">The numbers of the games whose case files are written: the three shortest, then
/// the shortest for each of the first <see cref="BotPlayReport.CardCases"/> cards.</param>
public sealed record BotPlayFinding(string Key, int Games, IReadOnlyList<BotPlayCard> Cards, string Example,
    IReadOnlyList<int> Cases, string? Known);

/// <summary>Groups a run's failures by class and says what the run covered.</summary>
public static class BotPlayReport
{
    public const int CardCases = 20;

    /// <summary>Rows of <c>class key TAB item URL</c> (<see cref="Majik.TestSupport.ExceptionList"/>).</summary>
    public const string KnownFile = "Majik.Bot.Tests/BotPlay/bot-play-known.tsv";

    /// <summary>
    /// The failures of one game, each as its class key with what the report shows about it. A class key
    /// names no card, deck or seat. Invariant violations on <see cref="InvariantAllowList"/> are tracked
    /// already and left out.
    /// </summary>
    public static IReadOnlyList<(string Key, string Signature, string Detail)> Failures(BotPlayGame game, GateGameResult result)
    {
        // Longest first, so a name inside another is not cut out of it; a two-faced card also by each face.
        var names = game.Decks.SelectMany(d => d.List).Select(e => e.Name)
            .SelectMany(n => n.Split(" // ").Append(n)).Distinct().OrderByDescending(n => n.Length).ToList();
        var found = result.Signatures.Select(s => (Key: ClassKey(s.Key, names), Signature: s.Key, Detail: s.Value)).ToList();
        found.AddRange(result.Violations
            .Where(v => !InvariantAllowList.TryGetIssue(v.Key, out _))
            .DistinctBy(v => v.Key)
            .Select(v => (Unnamed($"Invariant|{v.Key}", names) + (v.Circumstance is { } c ? $"|{c}" : ""),
                $"Invariant|{v.Key}", v.ToString())));
        return found.OrderBy(f => f.Key, StringComparer.Ordinal).ToList();
    }

    private static string ClassKey(string signature, IReadOnlyList<string> names)
    {
        var parts = signature.Split('|');
        switch (parts[0])
        {
            case "ZoneIntegrity":
                return $"ZoneIntegrity|{parts[^1]}";
            case "IllegalAnswer": // IllegalAnswer|seat|decision type|reason
                return Unnamed($"IllegalAnswer|{string.Join('|', parts.Skip(2))}", names);
            case "Fallback":
                return Unnamed(signature, names);
            default:
                return signature;
        }
    }

    private static string Unnamed(string text, IReadOnlyList<string> names) =>
        names.Aggregate(text, (t, name) => t.Contains(name, StringComparison.Ordinal)
            ? Regex.Replace(t, $@"(?<![\w]){Regex.Escape(name)}(?![\w])", "<card>")
            : t);

    /// <summary>One finding per class key, new ones first.</summary>
    public static IReadOnlyList<BotPlayFinding> Findings(BotPlayRun run, IReadOnlyDictionary<string, string> known)
    {
        return run.Played
            .SelectMany(p => Failures(p.Game, p.Result).Select(f => (p.Game, p.Result, Failure: f)))
            .GroupBy(x => x.Failure.Key, StringComparer.Ordinal)
            .Select(group =>
            {
                var shortest = group.DistinctBy(x => x.Game.Index)
                    .OrderBy(x => x.Result.Events).ThenBy(x => x.Game.Index).ToList();
                var cards = group.SelectMany(x => CardsOf(x.Game, x.Result, x.Failure).Select(name => (Name: name, x.Game, x.Result)))
                    .GroupBy(x => x.Name, StringComparer.Ordinal)
                    .Select(c => new BotPlayCard(c.Key,
                        c.OrderBy(x => x.Result.Events).ThenBy(x => x.Game.Index).First().Game.Index))
                    .OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
                return new BotPlayFinding(group.Key, shortest.Count, cards,
                    $"{shortest[0].Game}: {shortest[0].Failure.Detail}",
                    shortest.Take(3).Select(x => x.Game.Index).Concat(cards.Take(CardCases).Select(c => c.Case)).Distinct().ToList(),
                    known.GetValueOrDefault(group.Key));
            })
            .OrderBy(f => f.Known is not null).ThenBy(f => f.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The last spell cast before the failure, and the cards its detail names.</summary>
    private static IEnumerable<string> CardsOf(BotPlayGame game, GateGameResult result,
        (string Key, string Signature, string Detail) failure)
    {
        if (result.FirstSeen.TryGetValue(failure.Signature, out var seen) && seen.LastSpell is { } spell)
            yield return spell;
        foreach (var name in game.Decks.SelectMany(d => d.List).Select(e => e.Name).Distinct())
            if (failure.Detail.Contains(name, StringComparison.Ordinal)
                && Regex.IsMatch(failure.Detail, $@"(?<![\w]){Regex.Escape(name)}(?![\w])"))
                yield return name;
    }

    public static BotPlayCase CaseOf(BotPlayGame game, GateGameResult result, string commit)
    {
        var failures = Failures(game, result);
        var turns = failures.Select(f => result.FirstSeen.TryGetValue(f.Signature, out var seen) ? seen.Turn : result.Turns).ToList();
        return new BotPlayCase(commit, game, game.MaxTurns, turns.DefaultIfEmpty(result.Turns).Min(), result.Events,
            failures.Select(f => f.Signature).ToList());
    }

    /// <summary>Why the run is red; empty when it is not.</summary>
    public static IReadOnlyList<string> Verdict(BotPlayDecks decks, BotPlayRun run, IReadOnlyList<BotPlayFinding> findings)
    {
        var problems = new List<string>();
        if (run.Played.Count == 0) problems.Add("no game was played");
        // A bot that stops acting faults nothing: a cycle casts or plays about nine cards in ten.
        else if (CardsPlayed(decks, run) * 2 < decks.Dealt.Count)
            problems.Add($"only {CardsPlayed(decks, run)} of {decks.Dealt.Count} dealt cards were cast or played from hand");
        if (decks.Missing.Count > 0)
            problems.Add($"{decks.Missing.Count} playable cards are in no deck: {string.Join("; ", decks.Missing.Take(20))}");
        if (run.NotPlayed.Count > 0)
            problems.Add($"cycle incomplete: {run.NotPlayed.Count} games not played, with decks "
                + string.Join(", ", run.NotPlayed.SelectMany(g => g.Decks).Select(d => d.Name).Distinct().Order(StringComparer.Ordinal)));
        var grown = run.Played.Count(p => p.Result.Growth is not null);
        if (100L * grown > run.Played.Count)
            problems.Add($"{grown} of {run.Played.Count} games exceeded the battlefield limit (more than 1%)");
        problems.AddRange(findings.Where(f => f.Known is null).Select(f => $"new finding: {f.Key} ({f.Games} games)"));
        return problems;
    }

    private static int CardsPlayed(BotPlayDecks decks, BotPlayRun run)
    {
        var dealt = decks.Dealt;
        return run.Played.SelectMany(p => p.Result.Played).Where(dealt.Contains).Distinct(StringComparer.Ordinal).Count();
    }

    public static string Markdown(BotPlayDecks decks, BotPlayRun run, IReadOnlyList<BotPlayFinding> findings,
        IReadOnlyDictionary<string, string> known, IReadOnlyList<string> header)
    {
        var dealt = decks.Dealt;
        var played = CardsPlayed(decks, run);
        var text = new StringBuilder("## Bot games over the card pool\n\n");
        foreach (var line in header) text.AppendLine($"- {line}");
        text.AppendLine($"- decks: {decks.Commander.Count} Commander (four seats), {decks.TwoPlayer.Count} two-player");
        text.AppendLine($"- games played: {run.Played.Count}, not played: {run.NotPlayed.Count}");
        text.AppendLine($"- cards dealt into a deck: {dealt.Count}; cast or played from hand in these games: {played}");
        text.AppendLine($"- cards the deck check refused: {decks.Refused.Count}; playable cards in no deck: {decks.Missing.Count}");

        var grown = run.Played.Where(p => p.Result.Growth is not null).ToArray();
        text.AppendLine($"\n### Games stopped for battlefield growth ({grown.Length})\n");
        foreach (var (game, result) in grown)
        {
            var growth = result.Growth!;
            text.AppendLine($"- Game {game.Index}, `{OneLine(growth.Outcome)}` at turn {growth.Turn}, "
                + $"event {growth.Events} ({growth.Permanents} permanents)");
        }

        text.AppendLine($"\n### Findings ({findings.Count(f => f.Known is null)} new)\n");
        foreach (var f in findings)
        {
            text.AppendLine($"- `{f.Key}` in {f.Games} games ({f.Known ?? "new"})");
            var named = f.Cards.Select((c, i) => i < CardCases ? $"{c.Name} (case {c.Case})" : c.Name);
            text.AppendLine($"  - cards: {(f.Cards.Count == 0 ? "none named" : string.Join(", ", named))}");
            text.AppendLine($"  - cases: {string.Join(", ", f.Cases)}; e.g. {OneLine(f.Example)}");
        }
        foreach (var key in known.Keys.Where(k => findings.All(f => f.Key != k)).Order(StringComparer.Ordinal))
            text.AppendLine($"- not seen in this run (known): `{key}`");

        Section("Cards in no deck", decks.Missing);
        Section("Refused by the deck check", decks.Refused);
        return text.ToString();

        void Section(string title, IReadOnlyList<string> lines)
        {
            if (lines.Count == 0) return;
            text.AppendLine($"\n### {title} ({lines.Count})\n");
            foreach (var line in lines.Take(200)) text.AppendLine($"- {OneLine(line)}");
        }
    }

    private static string OneLine(string text) => text.ReplaceLineEndings(" ");
}
