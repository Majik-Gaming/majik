using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Game;

// CR 104.5, 800.4 — leaving the game. One procedure, the only way a player
// stops being in the game: a state-based loss, an effect, a concession, a draw.
public sealed partial class Game
{
    // Written on the game's flow, and by the one concession that ends the game
    // (ConcedeEndingTheGame, any thread): read and written under its own lock.
    private readonly List<Departure> _departures = new();
    private readonly record struct Request(int Seat, LeaveReason Reason, TaskCompletionSource Applied);
    private readonly Queue<Request> _concessions = new();
    private TaskCompletionSource?[]? _requested;
    // Outermost lock for input, before any remote's seat lock. Never hold
    // across cleanup, event publication, prompt delivery or an await.
    internal object InputGate => _concessions;
    internal DeparturePoint LastDeparturePoint { get; private set; }
    internal Func<DeparturePoint, int, int>? ReplayDeparture { get; set; }
    internal Func<Action?>? WakeDeparture { get; set; }
    internal Action? BeginIdle { get; set; }
    internal Action? EndIdle { get; set; }
    internal Action<DepartureInput>? RecordDeparture { get; set; }

    /// <summary>The number of the turn in progress; 0 before the first turn.
    /// Set by the turn as it begins.</summary>
    public int TurnNumber { get; internal set; }

    /// <summary>Every player who has left the game, in the order they left.</summary>
    public IReadOnlyList<Departure> Departures
    {
        get { lock (_departures) return _departures.ToList(); }
    }

    /// <summary>
    /// CR 104.2a — the result of the game as it stands: every player, how and
    /// on which turn they left, and the winner once every other player has
    /// left. Read at any time; final once the game is over.
    /// </summary>
    public GameStanding Standing => GameStanding.Of(Players, Departures);

    /// <summary>The players still in the game, in seat order.</summary>
    public IReadOnlyList<Player> PlayersInGame => Players.Where(p => !p.HasLost).ToList();

    /// <summary>
    /// CR 800.4a, 800.4h, 800.4j — the next player in turn order after
    /// <paramref name="player"/> who is still in the game; null when nobody
    /// else is. <paramref name="player"/> may have left the game.
    /// </summary>
    public Player? NextInTurnOrder(Player player) => NextInTurnOrder(Players, player);

    /// <summary><see cref="NextInTurnOrder(Player)"/> over a seat list.</summary>
    internal static Player? NextInTurnOrder(IReadOnlyList<Player> seats, Player player)
    {
        var at = -1;
        for (var i = 0; i < seats.Count && at < 0; i++)
        {
            if (ReferenceEquals(seats[i], player)) at = i;
        }
        // A player of no seat here: from the first seat on.
        for (var step = at < 0 ? 0 : 1; step < seats.Count; step++)
        {
            var next = seats[(Math.Max(at, 0) + step) % seats.Count];
            if (!next.HasLost) return next;
        }
        return null;
    }

    /// <summary><see cref="Leave(IReadOnlyList{Player}, LeaveReason)"/> for one player.</summary>
    public void Leave(Player player, LeaveReason reason)
    {
        ArgumentNullException.ThrowIfNull(player);
        Leave(new[] { player }, reason);
    }

    /// <summary>
    /// CR 104.5, 800.4a — <paramref name="players"/> leave the game, at the
    /// same time. The only way a player stops being in the game: a state-based
    /// loss (CR 704.5a-c, 704.6c), an effect (CR 104.3e), a concession
    /// (CR 104.3a) and a draw (CR 104.4) all come here. It is not a state-based
    /// action: it happens at once.
    ///
    /// <para>If fewer than two players are left, the game is over in the same
    /// instant (CR 104.1, 104.2a) and nothing else is done: a two-player game
    /// ends exactly as it did before a game could go on.</para>
    ///
    /// <para>Otherwise the game goes on and every step of CR 800.4a applies
    /// to all the leaving players together:</para>
    /// <list type="number">
    /// <item>every object the player owns leaves the game
    /// (<see cref="Services.ZoneService.RemoveFromGame"/>);</item>
    /// <item>every effect that gives the player control of an object or of a
    /// player ends;</item>
    /// <item>every object on the stack the player controls that is not
    /// represented by a card (an ability, a copy of a spell) ceases to
    /// exist;</item>
    /// <item>every object the player still controls is exiled;</item>
    /// <item>if the player had priority, it passes to the next player in turn
    /// order who is still in the game.</item>
    /// </list>
    /// <para>The effects the player's resolved spells and abilities made stay:
    /// CR 800.4a ends only those that give the player control, and CR 800.4m
    /// makes their "until your next turn" effects last until that turn would
    /// have begun.</para>
    ///
    /// <para>A <see cref="PlayerLostEvent"/> for each player is published
    /// afterwards (CR 603.9).</para>
    /// </summary>
    public void Leave(IReadOnlyList<Player> players, LeaveReason reason)
    {
        ArgumentNullException.ThrowIfNull(players);
        FinishLeave(Record(players, reason), reason);
    }

    private bool _faceDownRevealedAtGameEnd;

    /// <summary>CR 708.9 — the game has ended: every face-down permanent and
    /// spell is revealed, once. Called on the game's flow, or with no flow
    /// running (a concession that ended the game, <see cref="ConcedeEndingTheGame"/>).</summary>
    internal void RevealFaceDownAtGameEnd()
    {
        if (_faceDownRevealedAtGameEnd) return;
        _faceDownRevealedAtGameEnd = true;
        var permanents = Players.SelectMany(p => p.Zones.Battlefield.RetainedCardsView).OfType<Card>();
        var spells = Services.Stack.GetAll().OfType<Spell>().Where(s => !s.IsCopy).Select(s => s.Card).OfType<Card>();
        Services.Zones.RevealFaceDownAtGameEnd(permanents.Concat(spells).ToArray());
    }

    private void FinishLeave(IReadOnlyList<Player> leaving, LeaveReason reason,
        IReadOnlyDictionary<Player, PlayerLostEvent>? prepared = null)
    {
        if (leaving.Count == 0) return;
        using var scope = EnterRegistryScope();

        // CR 104.2a — the last player in the game wins at once, and with
        // nobody left it is a draw (CR 104.4a): the game has ended (CR 104.1).
        var continues = Players.Count(p => !p.HasLost) >= 2;
        var losses = prepared is null
            ? CaptureLosses(leaving, reason, continues)
            : leaving.Select(player => prepared[player]).ToArray();
        if (continues)
        {
            PassDesignationsOnDeparture();
            LeaveWithEverything(leaving);
            Services.Priority.PlayersLeft(leaving);
        }
        else RevealFaceDownAtGameEnd();

        foreach (var loss in losses) Services.EventBus.Publish(loss);
    }

    /// <summary>
    /// <see cref="Leave(IReadOnlyList{Player}, LeaveReason)"/> for players who
    /// may be of no game (services assembled by hand): flag all of those before
    /// publishing their losses on <paramref name="busWithoutAGame"/>.
    /// </summary>
    internal static void LeaveTheirGame(
        IReadOnlyList<Player> players, LeaveReason reason, IEventBus? busWithoutAGame,
        List<Action>? finishAfterMoves = null, IReadOnlyDictionary<Player, PlayerLostEvent>? prepared = null)
    {
        foreach (var seated in players.Where(p => p.Game is not null).GroupBy(p => p.Game!))
        {
            if (finishAfterMoves is null) seated.Key.Leave(seated.ToList(), reason);
            else
            {
                var leaving = seated.Key.Record(seated.ToList(), reason);
                finishAfterMoves.Add(() => seated.Key.FinishLeave(leaving, reason, prepared));
            }
        }

        var detached = players.Where(p => p.Game is null && !p.HasLost).Distinct().ToList();
        FlagLosses(detached);
        if (busWithoutAGame is null || detached.Count == 0) return;
        void Publish()
        {
            foreach (var player in detached) busWithoutAGame.Publish(new PlayerLostEvent(player, reason));
        }
        if (finishAfterMoves is null) Publish();
        else finishAfterMoves.Add(Publish);
    }

    /// <summary>CR 603.10f, 704.3, 800.4i. Remember what simultaneous losers controlled
    /// and match the loss listeners before any changes of the same state-based check.</summary>
    internal static IReadOnlyDictionary<Player, PlayerLostEvent> CaptureStateBasedLosses(IReadOnlyCollection<Player> losing)
    {
        var losses = new Dictionary<Player, PlayerLostEvent>(losing.Count);
        foreach (var seated in losing.Where(p => p.Game is not null).GroupBy(p => p.Game!))
        {
            var game = seated.Key;
            var leaving = seated.Where(p => !p.HasLost).ToList();
            game.RememberBattlefieldsOf(leaving);
            var continues = game.Players.Count(p => !p.HasLost) - leaving.Count >= 2;
            foreach (var loss in game.CaptureLosses(leaving, LeaveReason.Lost, continues))
                losses.Add(loss.Player, loss);
        }
        return losses;
    }

    private PlayerLostEvent[] CaptureLosses(IReadOnlyList<Player> leaving, LeaveReason reason, bool continues)
    {
        var losses = leaving.Select(player => new PlayerLostEvent(player, reason, TurnNumber)).ToArray();
        Services.Triggers.MatchPlayerLosses(losses, continues && reason != LeaveReason.Draw);
        return losses;
    }

    private static void FlagLosses(IReadOnlyList<Player> leaving)
    {
        foreach (var player in leaving) player.HasLost = true;
    }

    // CR 800.4i. One view for every named seat that leaves at this moment. A game that ends needs none (CR 104.1).
    private void RememberBattlefieldsOf(List<Player> leaving)
    {
        if (!Memory.TracksAnyBattlefield || !leaving.Exists(player => Memory.AwaitsBattlefieldOf(player.Ref))
            || Players.Count(p => !p.HasLost) - leaving.Count < 2) return;
        using var scope = EnterScope();
        var last = Layers.Legacy.LegacyBoard.Capture(this).Compute();
        foreach (var player in leaving) Memory.RecordBattlefieldOf(player.Ref, last);
    }

    /// <summary>Those of <paramref name="players"/> still in the game have
    /// left it, at the same time; returns them.</summary>
    private IReadOnlyList<Player> Record(IReadOnlyList<Player> players, LeaveReason reason)
    {
        foreach (var player in players) RequireSeated(player);
        lock (_departures)
        {
            var leaving = players.Where(p => !p.HasLost).Distinct().ToList();
            RememberBattlefieldsOf(leaving);
            var order = _departures.Count == 0 ? 1 : _departures[^1].Order + 1;
            FlagLosses(leaving);
            foreach (var player in leaving) _departures.Add(new Departure(player, reason, TurnNumber, order));
            return leaving;
        }
    }

    /// <summary>CR 734.1, 800.4a — apply a recorded departure to the position restored
    /// after a payment. Its loss announcements and passing of priority already happened.
    /// <paramref name="spells"/> include the cast objects from before that payment.</summary>
    internal void LeaveAsItWas(IReadOnlyList<Player> leaving, IReadOnlyList<Spell> spells)
    {
        using var scope = EnterRegistryScope();
        LeaveWithEverything(leaving, spells);
    }

    // CR 800.4a, steps 1 to 4 in its order, each over the whole departure.
    private void LeaveWithEverything(IReadOnlyList<Player> leaving, IReadOnlyList<Spell>? savedSpells = null)
    {
        var stack = Services.Stack;
        bool IsLeaving(Player? player) => player is not null && leaving.Contains(player);

        // 1. Every owned object leaves the game, even a permanent on another
        // battlefield or phased out (CR 702.26k). Sideboards are already outside (CR 400.11a).
        foreach (var spell in stack.GetAll().OfType<Spell>()
                     .Where(s => !s.IsCopy && IsLeaving(s.Card.Owner)).ToList())
        {
            stack.Remove(spell);
        }
        var owned = new List<Card>();
        foreach (var seat in Players)
        {
            foreach (var zone in InGameZones)
            {
                owned.AddRange(seat.Zones.GetZone(zone).RetainedCardsView.OfType<Card>()
                    .Where(c => IsLeaving(c.Owner)));
            }
        }
        foreach (var proposal in stack.BeingCast)
            if (proposal.Card is Card card && IsLeaving(card.Owner) && ZoneService.IsLiftedLibraryCast(card))
                owned.Add(card);
        // CR 603.6c, 603.10a. Match the leaves-the-battlefield abilities before
        // removing the batch. The leavers' own waiting abilities are dropped in step 3.
        Services.Zones.RemoveFromGame(owned, stack.BeingCast, () => RemoveEmblemsAndDungeons(leaving));
        foreach (var card in owned) Services.Triggers.UnbindCard(card);

        // 2. End effects giving a leaver control of objects or players.
        using (Services.Effects.ChangeTogether())
        {
            foreach (var player in leaving)
            {
                Services.Effects.EndControlGivenTo(player);
                Services.ControlPlayers.PlayerLeft(player);
            }
        }

        // 3. Abilities and spell copies on the stack cease to exist. Pending
        // and delayed abilities of the leavers cannot go on the stack (CR 800.4d).
        foreach (var ceasing in stack.GetAll()
                     .Where(o => IsLeaving(o.Controller) && o is not Spell { IsCopy: false }).ToList())
            stack.Remove(ceasing);
        foreach (var player in leaving) Services.Triggers.PlayerLeft(player);

        // 4. Exile the objects still controlled by any leaver together.
        // CR 702.26n. Include phased-out permanents whose control did not revert in step 2.
        var permanents = leaving.SelectMany(player => player.Zones.Battlefield.RetainedCardsView)
            .OfType<Permanent>().ToList();
        var spells = stack.GetAll().OfType<Spell>().Where(s => IsLeaving(s.Controller)).ToList();
        foreach (var spell in spells) stack.Remove(spell);
        if (savedSpells is not null)
            spells.AddRange(savedSpells.Where(s => !s.IsCopy && IsLeaving(s.Controller) && !spells.Contains(s)));

        using var together = Services.Zones.Simultaneously();
        foreach (var spell in spells)
            if (spell.Card.Zone == ZoneType.Stack) Services.Zones.MoveCard(spell.Card, ZoneType.Stack, ZoneType.Exile);
        foreach (var permanent in permanents)
            Services.Zones.MoveCard(permanent, ZoneType.Battlefield, ZoneType.Exile);
    }

    private void RemoveEmblemsAndDungeons(IReadOnlyList<Player> leaving)
    {
        using var change = Services.Effects.ChangeTogether();
        foreach (var player in leaving)
        {
            RemoveDungeonOfLeavingPlayer(player);
            foreach (var emblem in player.RemoveEmblems())
            {
                foreach (var ability in emblem.Abilities.OfType<ITriggeredAbility>())
                    Services.Triggers.UnregisterTriggeredAbility(ability);
                foreach (var effect in emblem.Effects)
                {
                    if (effect is ContinuousEffect continuous) Services.Effects.Unregister(continuous);
                    else (effect as IDisposable)?.Dispose();
                }
            }
        }
    }

    private static readonly ZoneType[] InGameZones =
        Enum.GetValues<ZoneType>().Where(z => z is not (ZoneType.None or ZoneType.Sideboard)).ToArray();

    // ── Conceding (CR 104.3a) ───────────────────────────────────────────

    /// <summary>
    /// CR 104.3a — <paramref name="player"/> concedes while the game is being
    /// run on another flow. A player may concede at any time; the game takes it
    /// up the next time it checks its state (before a player would receive
    /// priority, CR 117.5, and wherever state-based actions are checked), so
    /// that the player leaves between two game actions and never in the middle
    /// of one. Safe to call from any thread. The task completes once the player
    /// has left the game.
    /// </summary>
    public Task ConcedeWhenNextChecked(Player player) => QueueDeparture(player, LeaveReason.Conceded);

    internal Task QueueDeparture(Player player, LeaveReason reason)
    {
        Task applied;
        Action? wake;
        lock (InputGate) applied = EnqueueDeparture(player, reason, out wake);
        wake?.Invoke();
        return applied;
    }

    // Caller holds InputGate. Retire the exact offer before another input
    // can win, but never run a cancellation callback under the gate.
    private Task EnqueueDeparture(Player player, LeaveReason reason, out Action? wake)
    {
        RequireSeated(player);
        var seat = 0;
        while (!ReferenceEquals(Players[seat], player)) seat++;
        wake = null;
        // Keep the request through PlayerLost and immediate returns. A
        // reentrant duplicate joins exactly the same completion.
        if (_requested?[seat] is { } pending) return pending.Task;
        if (player.HasLost || _fixed || Players.Count(p => !p.HasLost) < 2) return Task.CompletedTask;
        _requested ??= new TaskCompletionSource?[Players.Count];
        var applied = _requested[seat] = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _concessions.Enqueue(new(seat, reason, applied));
        wake = Services.Decisions.Interrupt();
        return applied.Task;
    }

    /// <summary>
    /// CR 104.3a, 104.2a — <paramref name="player"/> concedes a game that this
    /// ends: at most one other player is in it. They have left it from this
    /// instant, and nothing else is done, because the game is over; that is why
    /// this one may be called from any thread while the game runs. Nothing is
    /// announced: the caller reveals the face-down objects
    /// (<see cref="RevealFaceDownAtGameEnd"/>) and publishes the
    /// <see cref="PlayerLostEvent"/> once the game's flow has stopped. False, and nothing changes, when the player
    /// has left already or two or more others would stay
    /// (<see cref="ConcedeWhenNextChecked"/> is for that).
    /// </summary>
    internal bool ConcedeEndingTheGame(Player player)
    {
        RequireSeated(player);
        lock (_departures)
        {
            if (player.HasLost) return false;
            if (Players.Count(p => !p.HasLost && !ReferenceEquals(p, player)) > 1) return false;
            return Record(new[] { player }, LeaveReason.Conceded).Count == 1;
        }
    }

    /// <summary>
    /// The game's flow has stopped with concessions still waiting: a game that
    /// two or more players are in takes them up now; in a game that is over
    /// they change nothing (CR 104.3a concedes a game in progress). Called on
    /// the game's flow, or with no flow running.
    /// </summary>
    internal ValueTask<bool> SettleConcessionsAsync() =>
        TakeUpConcessionsAsync(DepartureBoundary.Settlement);

    internal bool HasDepartures => _departures.Count != 0;
    internal int DepartureCount => _departures.Count;

    public bool HasPendingConcession
    {
        get { lock (InputGate) return _concessions.Count > 0; }
    }

    // Reserve these points even before the corresponding procedure owns
    // retries. Moving an existing drain into an unprepared procedure would
    // let it use an offer made against the old board.
    // Caller holds InputGate. Count both points of an attempt under one
    // lock and check the queue in the same critical section as its ordinal.
    private DeparturePoint AdvanceCheckpoint(DepartureBoundary boundary, int attempt = 0,
        DeparturePhase phase = DeparturePhase.Drain) =>
        LastDeparturePoint = new(LastDeparturePoint.Ordinal + 1, boundary, attempt, phase);

    internal DeparturePoint Checkpoint(DepartureBoundary boundary)
    {
        lock (InputGate) return AdvanceCheckpoint(boundary);
    }

    internal DeparturePoint? PendingCheckpoint(DepartureBoundary boundary, bool answered = false)
    {
        lock (InputGate)
        {
            // A bot answer lives in a separate stream. Preserve the completed
            // attempt on the marker so replay dispatches it before the loss.
            var point = answered
                ? AdvanceCheckpoint(boundary, LastDeparturePoint.Attempt, LastDeparturePoint.Phase)
                : AdvanceCheckpoint(boundary);
            ReplayDeparture?.Invoke(point, 0);
            return _concessions.Count != 0 ? point : null;
        }
    }

    internal void BeginDecisionAttempt(int attempt, DeparturePhase phase)
    {
        lock (InputGate)
        {
            AdvanceCheckpoint(DepartureBoundary.Decision, attempt, DeparturePhase.BeforeOffer);
            AdvanceCheckpoint(DepartureBoundary.Decision, attempt, phase);
        }
    }

    internal ValueTask<bool> TakeUpConcessionsAsync(DepartureBoundary boundary, CancellationToken ct = default)
    {
        return PendingCheckpoint(boundary) is { } point ? DrainDeparturesAsync(point, ct) : new(false);
    }

    // CR 104.1, 104.2a, 800.4a. Once a winner exists, settle the remaining
    // waiters without recording or applying another loss.
    internal async ValueTask<bool> DrainDeparturesAsync(DeparturePoint point, CancellationToken ct)
    {
        using var scope = point.Boundary is DepartureBoundary.PreStart or DepartureBoundary.Settlement
            ? EnterRegistryScope() : null;
        var order = 0;
        while (true)
        {
            Request request;
            lock (InputGate)
            {
                if (order > 0) ReplayDeparture?.Invoke(point, order);
                if (!_concessions.TryDequeue(out request)) return order != 0;
            }
            try
            {
                var player = Players[request.Seat];
                IReadOnlyList<Player> leaving = [];
                lock (InputGate)
                {
                    lock (_departures)
                    {
                        if (!player.HasLost && Players.Count(p => !p.HasLost) >= 2)
                            leaving = Record([player], request.Reason);
                    }
                    if (leaving.Count != 0)
                    {
                        RecordDeparture?.Invoke(new(request.Seat, request.Reason, point, order));
                        order++;
                    }
                }
                if (leaving.Count != 0)
                {
                    FinishLeave(leaving, request.Reason);
                    if (Players.Count(p => !p.HasLost) >= 2)
                        await Services.Triggers.DrainReturnsAsync(ct: ct).ConfigureAwait(false);
                }
                request.Applied.TrySetResult();
            }
            catch (Exception error)
            {
                request.Applied.TrySetException(error);
                throw;
            }
            finally
            {
                lock (InputGate) _requested![request.Seat] = null;
            }
        }
    }
}
