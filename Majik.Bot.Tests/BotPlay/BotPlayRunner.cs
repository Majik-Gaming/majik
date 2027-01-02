using System.Collections.Concurrent;
using Majik.Bot.Probes;
using Majik.Bot.Tests.FullGameGate;
using Majik.Core.Api;
using Majik.Core.Rules;
using Majik.TestSupport;

namespace Majik.Bot.Tests.BotPlay;

/// <summary>One game of a cycle: its number, seats (in order), format and game seed.</summary>
public sealed record BotPlayGame(int Index, GameFormat Format, IReadOnlyList<BotPlayDeck> Decks, int Seed)
{
    /// <summary>The game's turn cap, defaulting to the Commander gate's cap or 30 for two-player games.</summary>
    public int MaxTurns { get; init; } = Format == GameFormat.Commander ? CommanderAcceptanceEvidence.MaxTurns : 30;

    public override string ToString() => $"game {Index} {string.Join(" vs ", Decks.Select(d => d.Name))} seed {Seed} ({Format})";
}

public sealed record BotPlayRun(
    IReadOnlyList<(BotPlayGame Game, GateGameResult Result)> Played,
    IReadOnlyList<BotPlayGame> NotPlayed);

/// <summary>Deals the decks into games and plays them.</summary>
public static class BotPlayRunner
{
    private const int PermanentLimit = 2_000;

    /// <summary>The last turn of a dealt game in a test of something else than its cards. Every released card deals other
    /// decks, and a board that doubles at each upkeep takes minutes to the format's own last turn.</summary>
    public const int ShortGameTurns = 12;

    /// <summary>Every game of a cycle: each deck plays <paramref name="gamesPerDeck"/> games, each
    /// round at other tables. A short last table is filled with decks of the same round.</summary>
    /// <param name="firstIndex">The number of the first game, so that later rounds' games keep
    /// their own numbers.</param>
    public static IReadOnlyList<BotPlayGame> Schedule(BotPlayDecks decks, int cycleSeed, int gamesPerDeck, int firstIndex = 0)
    {
        var games = new List<BotPlayGame>();
        for (var round = 0; round < gamesPerDeck; round++)
        {
            Seat(decks.Commander, seats: 4, unchecked(cycleSeed * 1009 + round));
            Seat(decks.TwoPlayer, seats: 2, unchecked(cycleSeed * 1013 + round));
        }
        return games;

        void Seat(IReadOnlyList<BotPlayDeck> of, int seats, int seed)
        {
            if (of.Count == 0) return;
            var order = of.ToList();
            new Majik.Core.Random.GameRandom(seed).Shuffle(order);
            for (var i = 0; i < order.Count; i += seats)
            {
                var table = Enumerable.Range(i, seats).Select(n => order[n % order.Count]).ToArray();
                var format = seats == 4 ? GameFormat.Commander
                    : table.Any(d => d.Format == GameFormat.Vintage) ? GameFormat.Vintage : GameFormat.Legacy;
                var index = firstIndex + games.Count;
                games.Add(new BotPlayGame(index, format, table, unchecked(cycleSeed * 7919 + index)));
            }
        }
    }

    /// <param name="maxTurns">The game ends after this turn: its own <see cref="BotPlayGame.MaxTurns"/>, or
    /// <see cref="ShortGameTurns"/> in a test that runs on every pull request.</param>
    /// <param name="record">Whether each card's part in the game is recorded
    /// (<see cref="GateGameResult.Coverage"/>). It does not change the game.</param>
    /// <param name="configure">Called with the game before it starts.</param>
    public static async Task<GateGameResult> PlayAsync(BotPlayGame game, int maxTurns, bool record = true,
        Action<GameFacade>? configure = null)
    {
        var recorder = record ? new CoverageRecorder(game) : null;
        var result = await FullGameGateRunner.RunDecksAsync(
            game.Decks.Select(d => new CommanderGateDeck(d.Name, d.List)).ToArray(),
            game.Format, game.Seed, maxTurns, HangGuard.Bound,
            recorder is null ? null : recorder.Watch,
            facade =>
            {
                recorder?.Attach(facade);
                configure?.Invoke(facade);
            }, permanentLimit: PermanentLimit).ConfigureAwait(false);
        return result with { Coverage = recorder };
    }

    /// <summary>Plays <paramref name="games"/>, <paramref name="parallel"/> at once. No game starts
    /// once <paramref name="outOfTime"/> says so; those are reported as not played.</summary>
    public static async Task<BotPlayRun> RunAsync(IReadOnlyList<BotPlayGame> games, int parallel,
        Func<bool> outOfTime, Func<BotPlayGame, Task<GateGameResult>>? play = null)
    {
        play ??= game => PlayAsync(game, game.MaxTurns);
        var played = new ConcurrentBag<(BotPlayGame, GateGameResult)>();
        var left = new ConcurrentBag<BotPlayGame>();
        using var faults = FullGameGateRunner.CaptureHandlerFaults();
        await Parallel.ForEachAsync(games, new ParallelOptions { MaxDegreeOfParallelism = parallel }, async (game, _) =>
        {
            if (outOfTime()) left.Add(game);
            else played.Add((game, await play(game).ConfigureAwait(false)));
        });
        return new BotPlayRun(
            played.OrderBy(p => p.Item1.Index).ToList(),
            left.OrderBy(g => g.Index).ToList());
    }
}
