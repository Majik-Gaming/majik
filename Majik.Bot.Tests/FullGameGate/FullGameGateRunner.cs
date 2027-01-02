using System.Collections.Concurrent;
using System.Diagnostics;
using Majik.Bot.Heuristic;
using Majik.Bot.Probes;
using Majik.Bot.Tests.Invariants;
using Majik.Core.Api;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>One full game of the gate: the client's bot (<see cref="Majik.Bot.BotSeat"/>)
/// on both seats, unless <see cref="Chaos"/> names a seat ("A", "B" or "AB")
/// that a <see cref="Invariants.ChaosAgent"/> plays instead (#4465).</summary>
public sealed record GateGame(string DeckA, string DeckB, int Seed, string Chaos = "")
{
    public IReadOnlyList<string> AdditionalDecks { get; init; } = Array.Empty<string>();

    public override string ToString() =>
        $"{string.Join(" vs ", new[] { DeckA, DeckB }.Concat(AdditionalDecks))} seed {Seed}" +
        (Chaos.Length > 0 ? $" chaos {Chaos}" : "");
}

/// <summary>The battlefield crossed the bot game's permanent limit.</summary>
public sealed record BoardGrowth(string Card, int Turn, long Events, int Permanents)
{
    /// <summary>The failure of a game whose board held less than a tenth of the limit as that turn began.</summary>
    public const string WithinOneTurn = "Growth|WithinOneTurn";

    public string Outcome => $"Grown|{Card}";
}

/// <summary>The outcome of one gate game: the distinct failure signatures it
/// produced (each at most once per game) and its wall time.</summary>
public sealed record GateGameResult(GateGame Game, IReadOnlyDictionary<string, string> Signatures, TimeSpan Elapsed, int Turns)
{
    /// <summary><see cref="NoChangeDetector"/> signature → how many times it happened in this game.</summary>
    public IReadOnlyDictionary<string, int> NoChange { get; init; } = new Dictionary<string, int>();

    /// <summary>"A|signature" / "B|signature" → how many of those actions the seat controlled.</summary>
    public IReadOnlyDictionary<string, int> NoChangeBySeat { get; init; } = new Dictionary<string, int>();

    /// <summary>Seat letter ("A" is the first deck), "draw" (no winner, e.g. the
    /// turn cap), or "none" when the game did not finish.</summary>
    public string Winner { get; init; } = "none";

    public string Starter { get; init; } = "none";

    /// <summary>The Commander result, including which players actually left.</summary>
    internal IReadOnlyList<CommanderStandingRow> CommanderStanding { get; init; } = Array.Empty<CommanderStandingRow>();
    internal (string Seat, string Method)? LastPrompt { get; init; }

    /// <summary>Events the game published: with the winner and turns, the
    /// game's fingerprint for replay checks.</summary>
    public long Events { get; init; }
    public BoardGrowth? Growth { get; init; }

    /// <summary>Per signature, the turn it first appeared on and the last spell cast before it.</summary>
    public IReadOnlyDictionary<string, (int Turn, string? LastSpell)> FirstSeen { get; init; } =
        new Dictionary<string, (int, string?)>();

    /// <summary>The names of the cards cast as spells or put onto the battlefield from a hand.</summary>
    public IReadOnlySet<string> Played { get; init; } = new HashSet<string>();

    /// <summary>The broken invariants (#4465), report-only.</summary>
    public IReadOnlyList<InvariantViolation> Violations { get; init; } = Array.Empty<InvariantViolation>();

    /// <summary>What each card of the game did; null when the game was not recorded.</summary>
    internal BotPlay.CoverageRecorder? Coverage { get; init; }

    /// <summary>The game's shadow of the layer engine (#4587); null when it was
    /// played without one.</summary>
    public LayerShadow? Shadow { get; init; }
}

internal sealed record CommanderStandingRow(string Seat, int Place, LeaveReason? Left, int? LeftOnTurn);

/// <summary>
/// Runs gate games. Each game asserts (a) its game task does not fault,
/// (b) zone integrity (CR 400.1) at every step boundary, and (c) no contained
/// engine fault was reported on its flow, (d) no event handler threw (only
/// while <see cref="CaptureHandlerFaults"/> is open) and (e) no answer was
/// refused and no decision took its fallback (#4610). A failure becomes a stable
/// signature: exception type + top engine frame for faults, invariant name +
/// card name + zone pair for zone integrity, the tripped limit for a game the
/// loop safety net ended as a draw, and the last event type for a hang (a hang has
/// no frame to key on: the stuck flow's stack is not observable from here).
/// </summary>
public static class FullGameGateRunner
{
    private static readonly ICardRepository Repo = new EmbeddedCardRepository();

    // The handler-exception hook is process-wide; each game marks its own
    // async flow so an exception is attributed to the game it came from.
    private static readonly AsyncLocal<ConcurrentDictionary<string, string>?> CurrentGame = new();

    /// <summary>
    /// (f) A gate game whose bot had no policy for a question (it answered with the default and a
    /// <c>[bot-no-policy]</c> warning) gets a <c>BotNoPolicy|reason (kind)</c> signature. False
    /// outside a gate game.
    /// </summary>
    internal static bool TryRecordPolicyGap(string warning)
    {
        if (CurrentGame.Value is not { } sigs) return false;
        var about = warning[(warning.IndexOf(EntryDecisionPolicy.NoPolicyMarker, StringComparison.Ordinal)
            + EntryDecisionPolicy.NoPolicyMarker.Length)..];
        var end = about.IndexOf(": \"", StringComparison.Ordinal);
        sigs.TryAdd($"BotNoPolicy|{(end < 0 ? about : about[..end]).Trim()}", warning);
        return true;
    }

    private static readonly object HookLock = new();
    private static int _hookDepth;
    private static Action<Exception, GameEvent>? _previousHook;

    /// <summary>
    /// (d) While the returned scope is open, an exception thrown by an event
    /// handler in a gate game becomes a <c>HandlerFault|ExceptionType|top Majik
    /// frame</c> signature on that game. The bus isolates handlers and routes
    /// the exception to the process-wide GameFacade.OnEventHandlerError, which
    /// otherwise swallows it in Release and crashes the process in Debug.
    /// Attributed like contained faults, through the game's AsyncLocal (the
    /// hook runs synchronously on the publishing flow, or on a faulted async
    /// handler's continuation, which carries the same ExecutionContext).
    /// Faults on other flows go to the hook that was installed before. Scopes
    /// nest (a counter); the last one to close restores that hook.
    /// </summary>
    public static IDisposable CaptureHandlerFaults()
    {
        lock (HookLock)
        {
            if (_hookDepth++ == 0)
            {
                var previous = _previousHook = GameFacade.OnEventHandlerError;
                GameFacade.OnEventHandlerError = (ex, e) =>
                {
                    if (CurrentGame.Value is { } sigs)
                    {
                        sigs.TryAdd(Signature("HandlerFault", ex), $"{e.GetType().Name}: {ex.Message}");
                        return;
                    }
                    if (previous is not null) { previous(ex, e); return; }
#if DEBUG
                    // No previous hook: keep GameFacade's Debug default (fail loud).
                    var captured = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
                    ThreadPool.QueueUserWorkItem(_ => captured.Throw());
#endif
                };
            }
        }
        return new Restore(() =>
        {
            lock (HookLock)
            {
                if (--_hookDepth == 0)
                {
                    GameFacade.OnEventHandlerError = _previousHook;
                    _previousHook = null;
                }
            }
        });
    }

    private sealed class Restore(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;
        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }

    /// <summary>The gate's verdict over a set of results: signatures not on
    /// <paramref name="allowList"/> (new bugs), and listed signatures that no
    /// longer occur (fixed). Same-seed games replay identically (issue 3546),
    /// so a listed signature either occurs on every run or is gone: there is
    /// no intermittent exemption.</summary>
    public static (IReadOnlyList<string> Unlisted, IReadOnlyList<string> Vanished) Evaluate(
        IEnumerable<GateGameResult> results, IReadOnlyCollection<string> allowList)
    {
        var bySignature = results
            .SelectMany(r => r.Signatures.Keys.Select(s => (Signature: s, r.Game)))
            .GroupBy(x => x.Signature)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        var unlisted = bySignature.Where(g => !allowList.Contains(g.Key))
            .Select(g => $"{g.Key} ({g.Count()} games, e.g. {g.First().Game})").ToList();
        var vanished = allowList
            .Except(bySignature.Select(g => g.Key)).OrderBy(k => k, StringComparer.Ordinal).ToList();
        return (unlisted, vanished);
    }

    /// <summary>The shadow mode's verdict over a set of results (#4587): one
    /// line per difference between the layer engine and the legacy layer system
    /// that <see cref="LayerShadowBaseline"/> does not list. The gate and the
    /// soak fail on any, chaos games included.</summary>
    public static IReadOnlyList<string> LayerShadowProblems(IEnumerable<GateGameResult> results)
    {
        // One line per (effect class, characteristic), naming the first game that showed it.
        return results.OrderBy(r => r.Game.ToString(), StringComparer.Ordinal)
            .Where(r => r.Shadow is not null)
            .SelectMany(r => LayerShadowBaseline.Unlisted(r.Shadow!.Found).Select(line => (Line: line, r.Game)))
            .DistinctBy(x => x.Line[..x.Line.IndexOf(':')])
            .Select(x => $"{x.Line} e.g. {x.Game}")
            .ToList();
    }

    /// <param name="shadow">The game's shadow of the layer engine; omitted, it
    /// has none, because the shadow about doubles a game's time: only a caller
    /// that judges what it found asks for one (the gate for the games
    /// <see cref="FullGameGateTests.IsShadowed"/> names, the invariant soak for all).</param>
    public static Task<GateGameResult> RunAsync(GateGame game, int maxTurns, TimeSpan timeout,
        Action<GameFacade>? configure = null, Func<LayerShadow?>? shadow = null, int? permanentLimit = null,
        TimeProvider? clock = null)
    {
        string[] decks = [game.DeckA, game.DeckB];
        return RunAsync(game, maxTurns, timeout, Setup, CreateSeat, configure, shadow, permanentLimit: permanentLimit, clock: clock);

        GameFacade Setup(GameOptions options)
        {
            var facade = GameFacade.Create(new GameSetup(decks.Select((deck, i) =>
                new SeatSetup($"{deck}-{SeatLetter(i)}", Deck(deck))).ToArray(), Repo, options));
            // As the desktop client starts a game: fill each wishboard from its deck list.
            for (var i = 0; i < decks.Length; i++)
                facade.PopulateSideboard(facade.Seats[i], Cards(Majik.Bot.Decks.BotDeckCatalog.GetSideboard(decks[i])));
            return facade;
        }

        IPlayerAgent CreateSeat(GameFacade facade, Player player, int i) => game.Chaos.Contains(SeatLetter(i))
            ? new ChaosAgent(facade, player, unchecked(game.Seed * 31 + SeatLetter(i)))
            : CreateAgent(player, decks[i], game.Seed);
    }

    internal static Task<GateGameResult> RunCommanderAsync(IReadOnlyList<CommanderGateDeck> decks,
        int seed, int maxTurns, TimeSpan timeout) =>
        RunDecksAsync(decks, GameFormat.Commander, seed, maxTurns, timeout);

    /// <summary>A game of deck lists in <paramref name="format"/>, the client's bot on every seat.
    /// Every deck must pass the admission check at that seat count.</summary>
    internal static Task<GateGameResult> RunDecksAsync(IReadOnlyList<CommanderGateDeck> decks,
        GameFormat format, int seed, int maxTurns, TimeSpan timeout,
        Func<IPlayerAgent, IPlayerAgent>? wrap = null, Action<GameFacade>? configure = null, int? permanentLimit = null)
    {
        if (decks.Count is < GameFacade.MinSeats or > GameFacade.MaxSeats)
            throw new ArgumentOutOfRangeException(nameof(decks), decks.Count, "Unsupported seat count.");

        var problems = decks.Distinct().SelectMany(deck =>
            DeckCheck.Problems(deck.List, [], format, Repo, decks.Count)
                .Select(problem => $"{deck.Name}: {problem.Message}")).ToArray();
        if (problems.Length > 0)
            throw new InvalidOperationException($"{format} deck admission failed at {decks.Count} seats."
                + Environment.NewLine + string.Join(Environment.NewLine, problems));

        var game = new GateGame(decks[0].Name, decks[1].Name, seed)
        {
            AdditionalDecks = decks.Skip(2).Select(deck => deck.Name).ToArray(),
        };
        return RunAsync(game, maxTurns, timeout, Setup,
            (_, player, i) => wrap?.Invoke(CreateAgent(player, decks[i].Name, seed)) ?? CreateAgent(player, decks[i].Name, seed),
            configure, recordCommanderStanding: format == GameFormat.Commander, permanentLimit: permanentLimit);

        GameFacade Setup(GameOptions options) => GameFacade.Create(new GameSetup(
            decks.Select((deck, i) => SeatSetup.FromDeckList($"{deck.Name}-{SeatLetter(i)}", deck.List, Repo)).ToArray(),
            Repo, options with { Format = format, UnprovedCardsArePlayable = false }));
    }

    private static async Task<GateGameResult> RunAsync(GateGame game, int maxTurns, TimeSpan timeout,
        Func<GameOptions, GameFacade> setup, Func<GameFacade, Player, int, IPlayerAgent> createSeat,
        Action<GameFacade>? configure = null, Func<LayerShadow?>? shadow = null, bool recordCommanderStanding = false,
        int? permanentLimit = null, TimeProvider? clock = null)
    {
        var sigs = new ConcurrentDictionary<string, string>();
        CurrentGame.Value = sigs;
        // (c) the contained faults of this game's flow, no other game's.
        using var contained = Majik.Core.Game.EngineDiagnostics.Collect();
        var sw = Stopwatch.StartNew();
        int turns = 0;
        var winner = "none";
        var starter = "none";
        IReadOnlyList<CommanderStandingRow> standing = Array.Empty<CommanderStandingRow>();
        long eventCount = 0;
        BoardGrowth? growth = null;
        NoChangeDetector? noChange = null;
        var played = new HashSet<string>(StringComparer.Ordinal);
        var firstSeen = new Dictionary<string, (int Turn, string? LastSpell)>(StringComparer.Ordinal);
        string? lastSpell = null;
        int reachedTurn = 0;
        void Stamp()
        {
            if (sigs.Count == firstSeen.Count) return;
            foreach (var key in sigs.Keys) firstSeen.TryAdd(key, (reachedTurn, lastSpell));
        }
        InvariantMonitor? invariants = null;
        var layerShadow = shadow?.Invoke();
        try
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(game.Seed));
            invariants = new InvariantMonitor(recordLastPrompt: recordCommanderStanding);
            var facade = setup(new GameOptions { Observers = layerShadow is null ? [invariants] : [invariants, layerShadow] });
            var players = facade.Seats.ToArray();
            for (var i = 0; i < players.Length; i++)
            {
                var player = players[i];
                facade.ReplaceAgent(player.Id, invariants.Watch(createSeat(facade, player, i), player));
            }
            string Label(Player player) => SeatLetter(Array.IndexOf(players, player)).ToString();
            noChange = new NoChangeDetector(facade);
            configure?.Invoke(facade);

            // A runaway game the engine's LoopSafetyNet ended as a draw
            // (CR 104.4b): keyed on the limit that tripped (a stack-depth trip
            // carries 0 actions). The message names the turn, so it is detail.
            facade.EventBus.Subscribe<LoopSafetyNetTrippedEvent>(e =>
                sigs.TryAdd($"Draw|LoopSafetyNet|{(e.ActionsThisStep > 0 ? "ActionsPerStep" : "StackDepth")}", e.Message));

            // (b) CR 400.1 at every step boundary. A read-only walk of the zones.
            string lastEvent = "";
            int lastTurn = 0;
            string lastDetail = "";
            var atTurnStart = 0;
            using var timeoutStop = new CancellationTokenSource(timeout, clock ?? TimeProvider.System);
            using var gameStop = CancellationTokenSource.CreateLinkedTokenSource(timeoutStop.Token);
            facade.EventBus.SubscribeAll(e =>
            {
                eventCount++;
                lastEvent = e.GetType().Name; // a hang's signature (no stack of the stuck flow is available)
                if (e is Majik.Core.Domain.DomainEvents.StateBasedActionExecutedEvent sba) lastDetail = sba.ActionDescription;
                // Stamped before this event is read: what led to a new signature.
                Stamp();
                if (e is TurnStartedEvent ts)
                {
                    lastTurn = reachedTurn = ts.TurnNumber;
                    atTurnStart = Battlefield();
                }
                if (e is Majik.Core.Domain.DomainEvents.SpellCastEvent cast)
                {
                    lastSpell = cast.Spell.Card.Name;
                    played.Add(lastSpell);
                }
                if (e is CardMovedEvent
                    {
                        FromZone: Majik.Core.Zones.ZoneType.Hand, ToZone: Majik.Core.Zones.ZoneType.Battlefield,
                    } moved)
                    played.Add(moved.Card.Name);
                if (permanentLimit is { } limit && growth is null && !timeoutStop.IsCancellationRequested
                    && (e is CardMovedEvent { ToZone: ZoneType.Battlefield, FromZone: not ZoneType.Battlefield }
                        || e is PermanentPhasedInEvent))
                {
                    // A simultaneous move commits the complete batch before publishing its moves.
                    var count = Battlefield();
                    if (count > limit)
                    {
                        var most = players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>()
                            .GroupBy(permanent => permanent.GetEffectiveName(), StringComparer.Ordinal)
                            .Select(group => (Card: group.Key, Count: group.Count()))
                            .OrderByDescending(group => group.Count).ThenBy(group => group.Card, StringComparer.Ordinal)
                            .First();
                        growth = new BoardGrowth(most.Card, lastTurn, eventCount, count);
                        // CR 104.4b. A board that doubles takes turns to get here. From next to nothing within one
                        // turn is a loop that makes permanents: a finding, however rare it is.
                        if (atTurnStart * 10L < limit)
                            sigs.TryAdd(BoardGrowth.WithinOneTurn,
                                $"{game}: {most.Card}, {atTurnStart} to {count} permanents on turn {lastTurn}");
                        gameStop.Cancel();
                    }
                }
                if (e is not StepStartedEvent) return;
                foreach (var d in ZoneIntegrity.FindDuplicates(players))
                    sigs.TryAdd(d.Signature, $"{d.FirstZone} and {d.SecondZone}");
            });

            int Battlefield()
            {
                var count = 0;
                foreach (var player in players) count += player.Zones.Battlefield.Count;
                return count;
            }

            try
            {
                await facade.StartFullGameAsync(firstPlayerSlot: GameFacade.FirstPlayerSlot(game.Seed, players.Length), maxTurns: maxTurns,
                    ct: gameStop.Token, rng: new GameRandom(game.Seed)).ConfigureAwait(false);
                var result = await facade.FullGameTask!.ConfigureAwait(false);
                turns = result.TurnsPlayed;
                winner = result.Winner is null ? "draw" : Label(result.Winner);
                if (result.StartingPlayer is { } startingPlayer) starter = Label(startingPlayer);
                if (recordCommanderStanding)
                    standing = result.Standing.Rows.Select(row =>
                        new CommanderStandingRow(Label(row.Player), row.Place, row.Left, row.LeftOnTurn)).ToArray();
                // The engine can absorb the cancellation and end the game with
                // a normal result; a game that needed the timeout is still a hang.
            }
            catch (OperationCanceledException) when (gameStop.IsCancellationRequested)
            {
                // Both observed growth and the timeout can end a game through cancellation.
            }
            catch (Exception ex)
            {
                // (a) the game task faulted.
                sigs.TryAdd(Signature("GameFault", ex), ex.Message);
            }
            if (growth is null && timeoutStop.IsCancellationRequested)
                sigs.TryAdd($"Timeout|{lastEvent}", $"{game} exceeded {timeout.TotalSeconds:F0}s on turn {lastTurn} after {eventCount} events; last: {lastDetail}");
            foreach (var d in ZoneIntegrity.FindDuplicates(players))
                sigs.TryAdd(d.Signature, $"{d.FirstZone} and {d.SecondZone}");
            // A game that timed out may still be running: leave its state alone.
            if (facade.FullGameTask is { IsCompleted: true })
            {
                invariants.GameEnded();
                layerShadow?.Check();
            }
            // (e) #4610 — every answer is one its decision allows, and no
            // decision is left to its fallback: a bot, and the chaos seat,
            // answer every question put to them.
            foreach (var (signature, detail) in invariants.UnansweredOrRefused) sigs.TryAdd(signature, detail);
        }
        catch (Exception ex)
        {
            // Setup itself threw (deck build / Create).
            sigs.TryAdd(Signature("SetupFault", ex), ex.Message);
        }
        finally
        {
            CurrentGame.Value = null;
        }
        foreach (var fault in contained.Faults)
        {
            // Recorded as a Draw signature from the event above; the exception
            // is built, not thrown, so it has no frame to key on.
            if (fault.Exception is LoopSafetyNetException) continue;
            sigs.TryAdd(Signature("ContainedFault", fault.Exception), $"{fault.Context}: {fault.Exception.Message}");
        }
        Stamp();
        sw.Stop();
        return new GateGameResult(game, new Dictionary<string, string>(sigs), sw.Elapsed, growth?.Turn ?? turns)
        {
            NoChange = noChange?.Counts ?? new Dictionary<string, int>(),
            NoChangeBySeat = noChange?.SeatCounts ?? new Dictionary<string, int>(),
            Winner = winner,
            Starter = starter,
            CommanderStanding = standing,
            LastPrompt = invariants?.LastPrompt,
            Events = eventCount,
            Growth = growth,
            Played = played,
            FirstSeen = firstSeen,
            Violations = invariants?.Violations ?? Array.Empty<InvariantViolation>(),
            Shadow = layerShadow,
        };
    }

    internal static char SeatLetter(int index) => (char)('A' + index);

    /// <summary>The gate's bot for one seat: the bot a player meets in the
    /// desktop client (<see cref="Majik.Bot.BotSeat"/>, #3849).</summary>
    public static Majik.Bot.BotPlayerAgent CreateAgent(Majik.Core.Players.Player player, string deck, int seed) =>
        Majik.Bot.BotSeat.Create(player, deck, seed);

    private static List<ICard> Deck(string archetype) => Cards(Majik.Bot.Decks.BotDeckCatalog.Get(archetype));

    private static List<ICard> Cards(IReadOnlyList<string> names) =>
        names.Select(n => DeckCardShellBuilder.Build(Repo.GetByName(n)
                ?? throw new InvalidOperationException($"not in seed: {n}")))
            .ToList();

    /// <summary>"kind|ExceptionType|top engine frame". The message is left out:
    /// it carries per-game ids and would make the signature unstable.</summary>
    public static string Signature(string kind, Exception ex)
    {
        while (ex is AggregateException { InnerException: { } inner }) ex = inner;
        while (ex is System.Reflection.TargetInvocationException { InnerException: { } inner2 }) ex = inner2;
        return $"{kind}|{ex.GetType().Name}|{TopEngineFrame(ex)}";
    }

    /// <summary>The first stack frame inside Majik (not this harness),
    /// with async state machines and closures folded back to their method.</summary>
    public static string TopEngineFrame(Exception ex)
    {
        foreach (var frame in Majik.Core.Game.EngineDiagnostics.Origin(ex).GetFrames())
        {
            var method = frame.GetMethod();
            var type = method?.DeclaringType;
            if (method is null || type is null) continue;
            var name = method.Name;
            // <Method>d__12.MoveNext / <>c__DisplayClass.<Method>b__0 → Type.Method
            while (type.Name.StartsWith('<') && type.DeclaringType is { } outer)
            {
                if (!type.Name.StartsWith("<>")) name = Between(type.Name);
                type = outer;
            }
            if (name.StartsWith('<')) name = Between(name);
            var full = type.FullName ?? type.Name;
            if (!full.StartsWith("Majik.", StringComparison.Ordinal)) continue;
            if (full.StartsWith("Majik.Bot.Tests", StringComparison.Ordinal)) continue;
            return $"{full}.{name}";
        }
        return "<no engine frame>";
    }

    private static string Between(string s)
    {
        int a = s.IndexOf('<'), b = s.IndexOf('>');
        return a >= 0 && b > a + 1 ? s.Substring(a + 1, b - a - 1) : s;
    }
}
