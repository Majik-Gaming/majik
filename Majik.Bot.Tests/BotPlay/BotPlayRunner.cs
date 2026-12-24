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
    /// <summary>The Commander gate's cap for Commander, 30 for a two-player game.</summary>
    public int MaxTurns => Format == GameFormat.Commander ? CommanderAcceptanceEvidence.MaxTurns : 30;

    public override string ToString() => $"game {Index} {string.Join(" vs ", Decks.Select(d => d.Name))} seed {Seed} ({Format})";
}

public sealed record BotPlayRun(
    IReadOnlyList<(BotPlayGame Game, GateGameResult Result)> Played,
    IReadOnlyList<BotPlayGame> NotPlayed);

/// <summary>Deals the decks into games and plays them.</summary>
public static class BotPlayRunner
{
    /// <summary>Every game of a cycle: each deck plays <paramref name="gamesPerDeck"/> games, each
    /// round at other tables. A short last table is filled with decks of the same round.</summary>
    public static IReadOnlyList<BotPlayGame> Schedule(BotPlayDecks decks, int cycleSeed, int gamesPerDeck)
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
                games.Add(new BotPlayGame(games.Count, format, table, unchecked(cycleSeed * 7919 + games.Count)));
            }
        }
    }

    public static Task<GateGameResult> PlayAsync(BotPlayGame game, TimeSpan? timeout = null) =>
        FullGameGateRunner.RunDecksAsync(game.Decks.Select(d => new CommanderGateDeck(d.Name, d.List)).ToArray(),
            game.Format, game.Seed, game.MaxTurns, timeout ?? HangGuard.Bound);

    /// <summary>Plays <paramref name="games"/>, <paramref name="parallel"/> at once. No game starts
    /// once <paramref name="outOfTime"/> says so; those are reported as not played.</summary>
    public static async Task<BotPlayRun> RunAsync(IReadOnlyList<BotPlayGame> games, int parallel,
        Func<bool> outOfTime, Func<BotPlayGame, Task<GateGameResult>>? play = null)
    {
        play ??= game => PlayAsync(game);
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
