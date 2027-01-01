using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Random;
using Majik.Core.Rules.Sba;
using Majik.Core.Zones;

namespace Majik.Core.Services;

/// <summary>One card of a simultaneous move (<see cref="ZoneService.MoveCardsTo(IReadOnlyList{ZoneMove})"/>):
/// the card, where it goes, and for a move onto the battlefield who controls it
/// and whether it enters tapped (CR 110.5b).</summary>
public readonly record struct ZoneMove(ICard Card, ZoneType To, Player? Controller = null, bool EntersTapped = false)
{
    public (CounterType Type, int Amount)? EntersWith { get; init; }
    public AuraEntry? AuraEntry { get; init; }
    public bool EntersFlipped { get; init; }

    /// <summary>CR 701.21a. The move is a sacrifice, which is announced with it.</summary>
    internal bool Sacrificed { get; init; }
    internal Primitives.SacrificeCause SacrificeCause { get; init; }

    /// <summary>CR 107.3m. The X announced for the spell that becomes this permanent; null
    /// for every other entry, also a later one of the same card.</summary>
    internal int? CastX { get; init; }

    /// <summary>The ability that puts the card onto the battlefield, kept for "unless it was put onto the battlefield
    /// with this ability"; null for every other move.</summary>
    internal PutWithAbility? PutWith { get; init; }

    /// <summary>CR 401.7. Where in its owner's library the card goes: 0 is the top, null the
    /// bottom. Read only for a move to a library.</summary>
    internal int? LibraryIndex { get; init; }

    // The instruction named this incarnation before applying any of its gates (CR 400.7).
    internal ObjectRef? ExpectedObject { get; init; }
}

/// <summary>A committed move of an original object named by an awaited instruction (CR 400.7, 614.6).</summary>
internal readonly record struct CommittedZoneMove(ObjectRef Original, ZoneType From, ZoneType To,
    ObjectRef? Result, Player? ControllerBeforeDeparture = null, bool WasCreature = false)
{
    internal bool Rebounded { get; init; }
}

/// <summary>
/// #5293 — cards that the rules move at the same time move as one event (CR
/// 704.3 state-based actions, "destroy all", "exile all", "each player
/// sacrifices", players leaving the game, CR 800.4a).
///
/// <para>The one mechanism, in this order:</para>
/// <list type="number">
/// <item>each card's move is offered to the replacement effects first (CR 614,
/// 616.1), as the caller asks for it, before anything has moved;</item>
/// <item>its last known information is read then (CR 603.10a: its controller,
/// types and subtypes, and its power, toughness and granted triggers as it
/// leaves), so no card's information depends on another card of the event
/// having moved already;</item>
/// <item>when the scope ends all the moves are made, the entries inside
/// <see cref="Majik.Core.Game.TimestampAuthority.Together"/> (CR 613.7m);</item>
/// <item>then each move is announced (<see cref="CardMovedEvent"/>, marked with
/// the one <see cref="SimultaneousMoves"/> they share) and after them
/// <see cref="CardsMovedTogetherEvent"/>: the trigger manager evaluates every
/// leaves-the-battlefield ability against the game as it was before the event
/// (CR 603.6, 603.10a) and the effects that end with one of them ("for as long
/// as", CR 611.2b) end only after that.</item>
/// </list>
/// A move made outside a scope is a batch of one: the same stages, announced at
/// once, with no batch marker.
/// </summary>
public partial class ZoneService
{
    private SimultaneousScope? _simultaneous;

    /// <summary>CR 603.10a — what the game knew of a moving object immediately
    /// before the move.</summary>
    private readonly record struct MoveLki(
        Player? Controller,
        List<CardType>? Types,
        List<CardSubtype>? Subtypes,
        bool LeftFaceDownExile,
        FaceDownDeparture? LeftFaceDown,
        bool WasToken, ICardObservation? Departure);

    /// <summary>A move made and not yet announced.</summary>
    internal readonly record struct Announcement(
        CardMovedEvent Moved,
        IReadOnlyList<(CounterType Type, int Amount)> EntryCounters,
        PermanentSacrificedEvent? Sacrifice = null, int? UnlockedDoor = null, Card.StackPowerSnapshot? StackPower = null,
        SettledEntry? Entry = null, ObjectRef? Result = null);

    internal readonly record struct SettledEntry(Permanent Entrant, ObjectRef Reference, Action<Permanent, ObjectRef> Notify);

    private readonly record struct PendingMove(
        ICard Card,
        ZoneType From,
        ZoneMoveIntent Intent,
        IReadOnlyCollection<Player>? FaceDownLookers,
        (Zone Zone, int? Index)? Direct,
        Action<Permanent>? OnEntered,
        Decisions.IDecisions? Decisions,
        ObjectRef? Expected = null)
    {
        public bool IsReversal { get; init; }
        public bool IsPrepared { get; init; }
        public Action<Permanent, ObjectRef>? OnCommittedEntry { get; init; }
        public Action<Permanent, ObjectRef>? OnSettledEntry { get; init; }
        public Predicate<ICard>? EntryAllowed { get; init; }
        public bool IsCurrent => IsCurrentMove(Card, From, Expected);
    }

    /// <summary>Whether a simultaneous move is open (its moves are waiting).</summary>
    internal bool IsMovingSimultaneously => _simultaneous is not null;

    /// <summary>
    /// CR 704.3, 603.10a — until the returned scope is disposed, every move made
    /// through this service (<see cref="MoveCard"/>, <see cref="MoveCardTo"/>,
    /// <see cref="MoveCardAsync"/>, <see cref="ExileFaceDown"/>) is part of one
    /// event. Each move is offered to replacement effects. When the scope ends,
    /// last known information for every accepted move is read from the same board
    /// before any of them are made and announced. A card already moving in the scope is not moved again
    /// (the first move stands). A scope opened inside another joins it. Battlefield entries by direct
    /// add or token creation participate in the same event.
    /// </summary>
    public IDisposable Simultaneously()
    {
        if (_simultaneous is not null) return Joined.Instance;
        _simultaneous = new SimultaneousScope(this);
        return _simultaneous;
    }

    /// <summary><see cref="Simultaneously()"/> on the zone service of the game
    /// <paramref name="player"/> is seated in; nothing outside a game.</summary>
    public static IDisposable SimultaneouslyIn(Player? player) =>
        (player is null ? null : ZoneServiceRegistry.Get(player))?.Simultaneously() ?? Joined.Instance;

    /// <summary><see cref="Simultaneously()"/> on the zone service of the game
    /// <paramref name="players"/> are seated in; nothing outside a game.</summary>
    public static IDisposable SimultaneouslyIn(IEnumerable<Player> players)
    {
        ArgumentNullException.ThrowIfNull(players);
        foreach (var player in players)
            if (ZoneServiceRegistry.Get(player) is { } zones) return zones.Simultaneously();
        return Joined.Instance;
    }

    /// <summary>
    /// #5293 — move <paramref name="moves"/> at the same time (CR 704.3, 603.10a,
    /// 613.7m): the one way several cards move as one event. Each card is
    /// offered to the replacement effects in the order given (give them in APNAP
    /// order of the players affected, CR 616.1), then all move, then each move
    /// is announced with its last known information.
    /// </summary>
    public void MoveCardsTo(IReadOnlyList<ZoneMove> moves)
    {
        ArgumentNullException.ThrowIfNull(moves);
        using (Simultaneously())
        {
            for (var i = 0; i < moves.Count; i++)
            {
                var (card, to, controller, tapped) = moves[i];
                MoveCard(card, card.Zone, to, controller, tapped);
            }
        }
    }

    /// <summary>CR 603.2c. Snapshot the members of one instruction before any replacements
    /// or zone changes, preserving their order (including a randomized library bottom).</summary>
    internal static void MoveNonbattlefieldCards(IEnumerable<ICard> cards, ZoneType destination, ZoneService? zones = null) =>
        MoveNonbattlefieldCards(cards.Select(card => new ZoneMove(card, destination)).ToArray(), zones);

    /// <summary>The same when one instruction sends its cards to more than one zone ("one into your hand and the
    /// rest into your graveyard"): one event (CR 603.10a).</summary>
    internal static void MoveNonbattlefieldCards(IReadOnlyList<ZoneMove> moves, ZoneService? zones = null)
    {
        if (moves.Count == 0) return;
        if (moves.Any(move => move.To == ZoneType.Battlefield || move.Card.Zone == ZoneType.Battlefield))
            throw new ArgumentException("Battlefield moves require the awaited move operation.", nameof(moves));
        var first = moves[0].Card;
        var player = first.Owner ?? ((first as Card)?.HeldBy as Zone)?.Player;
        zones ??= player?.Game?.Services.Zones ?? ZoneServiceRegistry.Get(player) ?? Game.GameBuilder.BuildDetached().Services.Zones;
        zones.MoveCardsTo(moves);
    }

    /// <summary>One instruction moves cards of <paramref name="player"/> to several places at once ("put the lands into
    /// your hand and the rest into your graveyard"). Outside a game the cards move between the lists.</summary>
    internal static ValueTask MoveCardsOfAsync(Player player, IReadOnlyList<ZoneMove> moves, ResolutionContext ctx) =>
        moves.Count == 0 ? ValueTask.CompletedTask
            : (player.Game?.Services.Zones ?? ZoneServiceRegistry.Get(player) ?? Game.GameBuilder.BuildDetached().Services.Zones)
                .MoveCardsToAsync(moves, ctx);

    /// <summary>
    /// Awaited form of <see cref="MoveCardsTo(IReadOnlyList{ZoneMove})"/>. Moving the objects, announcing the event
    /// and making the immediate returns it causes (CR 610.3) are one operation: when it
    /// completes, the next instruction may begin. A replacement that asks a player
    /// (CR 614.12, 616.1) is asked through <paramref name="ctx"/>. Within a replacement
    /// that is preparing an event, this call contributes its moves to the enclosing event.
    /// Their choices precede commitment, and their entry callbacks run at that commitment.
    /// </summary>
    /// <param name="prepared">What the same event does to the objects that stay, once every
    /// replacement has been applied and before the first move is announced.</param>
    public ValueTask MoveCardsToAsync(IReadOnlyList<ZoneMove> moves, ResolutionContext ctx, Action? prepared = null) =>
        MoveTogetherAsync(Plan(moves), ctx, beforeCommit: prepared);

    /// <summary>CR 401.4. One instruction puts cards into the same position in their owner's library.</summary>
    internal ValueTask MoveInLibraryOrderAsync(IReadOnlyList<ZoneMove> moves, ResolutionContext ctx) =>
        MoveTogetherAsync(Plan(moves), ctx, chooseLibraryOrder: true);

    /// <summary>CR 401.4. Keep the random bottom order private, separate from the public move sequence.</summary>
    internal ValueTask MoveToRandomLibraryBottomAsync(IReadOnlyList<ZoneMove> moves, Player owner,
        ResolutionContext ctx) =>
        MoveTogetherAsync(Plan(moves), ctx, randomLibraryOrderFor: owner);

    /// <summary>Commit a batch and report the moves of its original proposals, including destination redirects.
    /// A replacement's contributed instructions have their own outcomes, even when they move an original object.</summary>
    internal ValueTask<IReadOnlyList<CommittedZoneMove>> MoveCardsReportingAsync(IReadOnlyList<ZoneMove> moves,
        ResolutionContext ctx, Action? prepared = null, Action<IReadOnlyList<CommittedZoneMove>>? placed = null,
        Predicate<ICard>? stillAllowed = null)
    {
        RequireReportableMove();
        var plan = Plan(moves);
        if (stillAllowed is not null)
            for (var i = 0; i < plan.Count; i++)
                plan[i] = plan[i] with { EntryAllowed = stillAllowed };
        return ReportMoves(plan, ctx, prepared, placed);
    }

    private void RequireReportableMove()
    {
        if (_simultaneous is not null)
            throw new InvalidOperationException("A replacement contribution cannot read committed moves while its event is preparing.");
    }

    private ValueTask<IReadOnlyList<CommittedZoneMove>> ReportMoves(IReadOnlyList<PlannedMove> plan, ResolutionContext ctx,
        Action? prepared, Action<IReadOnlyList<CommittedZoneMove>>? placed)
    {
        if (plan.Count == 0 && prepared is null) return ValueTask.FromResult<IReadOnlyList<CommittedZoneMove>>([]);
        var committed = placed is null ? new List<CommittedZoneMove>(plan.Count) : new ObservedMoves(plan.Count, placed);
        return CommitReportingAsync(plan, ctx, prepared, new MoveReports(StampsOf(plan), committed));
    }

    private ValueTask<IReadOnlyList<CommittedZoneMove>> CommitReportingAsync(IReadOnlyList<PlannedMove> plan,
        ResolutionContext ctx, Action? prepared = null) => ReportMoves(plan, ctx, prepared, placed: null);

    private async ValueTask<IReadOnlyList<CommittedZoneMove>> CommitReportingAsync(IReadOnlyList<PlannedMove> plan,
        ResolutionContext ctx, Action? prepared, MoveReports reports)
    {
        await MoveTogetherAsync(plan, ctx, beforeCommit: prepared, reports: reports).ConfigureAwait(false);
        return reports.Committed;
    }

    /// <summary>CR 704.3, 704.8: prepare destruction and moves in the same event;
    /// the pass owns rediscovery and the non-move writes.</summary>
    internal ValueTask MoveForStateCheckAsync(IReadOnlyList<SbaPass.Move> moves, SbaPass pass, CancellationToken ct)
    {
        RequireReportableMove();
        var plan = new List<PlannedMove>(moves.Count);
        var replaced = false;
        foreach (var move in moves)
        {
            var card = Revealed(move.Source.Card);
            if (!move.Source.IsCurrent) continue;
            var named = new ZoneMove(card, move.To) { Sacrificed = move.Sacrificed, ExpectedObject = move.Source.Reference };
            if (IntentFor(named, move.Source.Zone) is not { } intent) continue;
            plan.Add(new(intent) { StateCheckMove = move });
            replaced |= move.Destroy && pass.ReplacesDestruction(move.Source) || _replacements?.AppliesTo(intent) == true;
        }
        var reports = new MoveReports(StampsOf(plan), new List<CommittedZoneMove>(plan.Count));
        if (replaced) return MoveTogetherAsync(plan, pass.ReplacementContext(moves, ct), reports: reports, stateCheck: pass);
        CommitUnreplaced(plan, reports, pass);
        return ValueTask.CompletedTask;
    }

    // CR 614.1. Most deaths have no replacement: nobody is asked and nothing joins the event, so the
    // moves commit as found. The same scope matches, writes and announces them.
    private void CommitUnreplaced(List<PlannedMove> plan, MoveReports reports, SbaPass pass)
    {
        pass.CaptureLosses();
        using (var together = new SimultaneousScope(this, reports: reports, commitWrites: pass.CommitWrites))
            for (var i = 0; i < plan.Count; i++)
            {
                var intent = plan[i].Intent;
                pass.PrepareReport(plan[i].StateCheckMove!.Value);
                together.InstructionIndex = i;
                together.Add(new PendingMove(intent.Card, intent.FromZone, intent, null, null, null, null, reports.Originals[i]));
            }
        pass.Finish(reports.Committed);
    }

    /// <summary>The returns of one departure event, made by the boundary that is already running.</summary>
    internal ValueTask CommitReturnsAsync(IReadOnlyList<ZoneMove> moves, ResolutionContext ctx) =>
        MoveTogetherAsync(Plan(moves), ctx, returning: true);

    private List<PlannedMove> Plan(IReadOnlyList<ZoneMove> moves, EntryCounters.ConditionalEntryCounters? counters = null)
    {
        ArgumentNullException.ThrowIfNull(moves);
        var planned = new List<PlannedMove>(moves.Count);
        var seen = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        foreach (var named in moves)
        {
            var move = named with { Card = Revealed(named.Card) };
            if (move.ExpectedObject is { } expected && (MoveIdentity(move.Card) as Card)?.Ref != expected) continue;
            if (!seen.Add(move.Card) || IntentFor(move, move.Card.Zone) is not { } intent) continue;
            if (counters is not null) intent = new ZoneMoveIntent.WithConditionalCounters(intent, counters);
            planned.Add(move is { To: ZoneType.Library, LibraryIndex: not null, Card.Owner.Zones.Library: Zone library }
                ? new(intent, (library, move.LibraryIndex)) : new(intent));
        }
        return planned;
    }

    /// <summary>One object of an awaited event, as the instruction moves it.</summary>
    private readonly record struct PlannedMove(
        ZoneMoveIntent Intent, (Zone Zone, int? Index)? Direct = null, Action<Permanent>? OnEntered = null)
    {
        public Action<Permanent, ObjectRef>? OnCommittedEntry { get; init; }
        public Action<Permanent, ObjectRef>? OnSettledEntry { get; init; }
        public Predicate<ICard>? EntryAllowed { get; init; }
        public SbaPass.Move? StateCheckMove { get; init; }
    }

    private readonly record struct MoveReports(ObjectRef?[] Originals, List<CommittedZoneMove> Committed)
    {
        internal Action<IReadOnlyList<CommittedZoneMove>>? Placed => (Committed as ObservedMoves)?.Placed;
    }

    // An inline callback in MoveReports added 8 bytes to every simultaneous scope, including nonreporting moves.
    // Keep it on the report list only when a caller needs outcomes before zone announcements.
    private sealed class ObservedMoves(int capacity, Action<IReadOnlyList<CommittedZoneMove>> placed)
        : List<CommittedZoneMove>(capacity)
    {
        internal Action<IReadOnlyList<CommittedZoneMove>> Placed { get; } = placed;
    }

    private static ObjectRef?[] StampsOf(IReadOnlyList<PlannedMove> moves)
    {
        var stamps = new ObjectRef?[moves.Count];
        for (var i = 0; i < stamps.Length; i++) stamps[i] = (MoveIdentity(moves[i].Intent.Card) as Card)?.Ref;
        return stamps;
    }

    /// <summary>
    /// The one awaited move. Every entry is prepared against the battlefield as it is
    /// before the event, in APNAP order of the choosers (CR 101.4, 614.12); then all of
    /// them commit, are announced as one event, and the returns that event causes are made.
    /// </summary>
    private async ValueTask MoveTogetherAsync(IReadOnlyList<PlannedMove> moves, ResolutionContext ctx,
        bool returning = false, Action? beforeCommit = null, MoveReports? reports = null, ObjectRef? singleOrigin = null,
        bool chooseLibraryOrder = false, Func<IReadOnlyList<NewEntry>, ValueTask>? chooseEntry = null,
        Player? randomLibraryOrderFor = null, SbaPass? stateCheck = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        if (_simultaneous is { Batch: not null } preparing)
        {
            if (chooseEntry is not null || randomLibraryOrderFor is not null)
                throw new InvalidOperationException("A batch that orders its entries needs its own awaited move.");
            preparing.Include(moves, ctx, beforeCommit, singleOrigin: singleOrigin);
            return;
        }
        if (_simultaneous is not null)
            throw new InvalidOperationException(
                "An awaited move cannot join an open simultaneous move: name every card of the event in MoveCardsToAsync (CR 101.4).");
        // CR 610.3 - a return an earlier event owes comes before this one.
        var triggers = (ctx.Controller ?? (moves.Count == 0 ? null : moves[0].Intent.Card.Owner))?.Game?.Services.Triggers;
        if (!returning && stateCheck is null && triggers is not null) await triggers.DrainReturnsAsync(ctx).ConfigureAwait(false);
        if (moves.Count == 0)
        {
            beforeCommit?.Invoke();
            if (stateCheck is not null)
            {
                stateCheck.CaptureLosses();
                stateCheck.CommitWrites(false);
                stateCheck.Finish([]);
            }
            return;
        }

        // A single offered entry can already name its object before any owed returns drain (CR 400.7).
        var stamps = reports?.Originals ?? (singleOrigin is { } held ? [held] : StampsOf(moves));
        var answers = new EntryAnswers();
        while (true)
        {
            var batch = new EntryBatch(answers, stateCheck);
            Action<bool>? commitWrites = null;
            if (stateCheck is not null)
            {
                beforeCommit = () =>
                {
                    stateCheck.CaptureLosses();
                    batch.SpendReplacements();
                };
                commitWrites = stateCheck.CommitWrites;
            }
            var together = new SimultaneousScope(this, beforeCommit, batch, ctx, reports, commitWrites);
            if (randomLibraryOrderFor is not null) together.OrderLibraryArrivalsRandomlyFor(randomLibraryOrderFor);
            // CR 614.6. A replacement can contribute further moves to this very event.
            // Collect them before asking for the first replacement, just as Simultaneously does.
            _simultaneous = together;
            try
            {
                try
                {
                    await PrepareTogetherAsync(moves, stamps, together, batch, ctx).ConfigureAwait(false);
                }
                finally
                {
                    _awaitedPreparation = default;
                    _simultaneous = null;
                }
                // Entry payments and the returns they cause precede the modified event.
                await batch.ApplyPaymentsAsync(ctx.Ct).ConfigureAwait(false);
                if (chooseEntry is not null)
                    await chooseEntry(together.EntriesForChoices()).ConfigureAwait(false);
                if (chooseLibraryOrder)
                    await together.ChooseLibraryOrderAsync(ctx, moves[0].Direct?.Index).ConfigureAwait(false);
            }
            catch (EntryBoardChanged)
            {
                together.Abandon(retrying: stateCheck is null);
                if (stateCheck is not null) throw;
                answers.PrepareAgain();
                continue;
            }
            catch
            {
                together.Abandon();
                throw;
            }
            together.Dispose();
            if (stateCheck is not null) stateCheck.Finish(reports!.Value.Committed);
            break;
        }
        // The SBA coordinator stops before returns when the committed losses end the game.
        if (!returning && stateCheck is null && triggers is not null) await triggers.DrainReturnsAsync(ctx).ConfigureAwait(false);
    }

    // CR 104.3a. Leaving during an entry decision is a separate event. Restore
    // the preparation scope afterwards so the original instruction can retry.
    internal async ValueTask TakeUpEntryConcessionsAsync(Game.Game game, Game.DeparturePoint point, CancellationToken ct)
    {
        var preparing = _simultaneous;
        var awaited = _awaitedPreparation;
        _simultaneous = null;
        _awaitedPreparation = default;
        try { await game.DrainDeparturesAsync(point, ct).ConfigureAwait(false); }
        finally
        {
            _awaitedPreparation = awaited;
            _simultaneous = preparing;
        }
    }

    // Keep the undispatched inputs visible to replacements that stage a manifest.
    // A nested event can prepare independently while the original event is suspended.
    private (IReadOnlyList<Preparation>? Inputs, int Next) _awaitedPreparation;

    // CR 616.1. Use the same affected player for APNAP as for replacement choices,
    // including a departing permanent's current controller.
    private readonly record struct Preparation(PlannedMove Move, ObjectRef? Stamp, ResolutionContext Context, int Index, int Order = 0)
    {
        public EntryBatch.Position Position => new(Index, Order);
        public Player? Chooser => ((IReplaceableEvent)Move.Intent).AffectedPlayer;
        public bool IsCurrent => IsCurrentMove(Move.Intent.Card, Move.Intent.FromZone, Stamp)
            && Move.EntryAllowed?.Invoke(Move.Intent.Card) != false
            && !RefusedForALeaver(Move.Intent.Card, Move.Intent.ToZone, Move.Intent.Controller);
    }

    private enum PreparationStatus { Ready, Deferred, Discard }

    private async ValueTask PrepareTogetherAsync(IReadOnlyList<PlannedMove> moves, ObjectRef?[] stamps,
        SimultaneousScope together, EntryBatch batch, ResolutionContext ctx)
    {
        ctx = ctx with { EntryBatch = batch };
        var game = ctx.Game;
        var seats = batch.StateCheck?.Players ?? game?.AllPlayers ?? ctx.Controller?.Game?.Players ?? [];
        var active = batch.StateCheck is null ? game?.ActivePlayer ?? ctx.Controller?.Game?.Services.Effects.ActivePlayer : null;
        IReadOnlyList<Preparation> Ordered(List<Preparation> remaining) => remaining.Count < 2 ? remaining :
            ApnapOrdering.By(remaining, static input => input.Chooser, seats, active);

        var named = new List<Preparation>(moves.Count);
        for (int i = 0; i < moves.Count; i++) named.Add(new(moves[i], stamps[i], ctx, i));
        _awaitedPreparation = (named, 0);
        together.ReserveInitial(named);
        batch.RejoinMoves();
        if (together.TakeNewInputs() is { } retained)
            named = named.Concat(retained).OrderBy(input => input.Index).ToList();
        var pending = Ordered(named);
        for (int i = 0; i < pending.Count; i++)
        {
            var input = pending[i];
            if (batch.StateCheck is not null && _replacements is { } replacements && i + 1 < pending.Count)
            {
                var next = await ChooseSharedReplacementInput(input, pending, i, replacements, batch).ConfigureAwait(false);
                if (next != i)
                {
                    var reordered = pending.ToList();
                    input = reordered[next];
                    reordered.RemoveAt(next);
                    reordered.Insert(i, input);
                    pending = reordered;
                }
            }
            _awaitedPreparation = (pending, i);
            if (together.DeferForClaimedContribution(input, pending, i + 1)) continue;
            together.InstructionIndex = input.Index;
            batch.Preparing = input.Position;
            if (together.SchedulePreparation(input))
            {
                if (batch.StateCheck is { } pass)
                {
                    var choiceContext = input.Context with { EntryBatch = batch, ReplacementTarget = input.Move.Intent.Card };
                    var shouldMove = true;
                    if (input.Move.StateCheckMove is { } stateMove)
                    {
                        var destroyed = stateMove.Destroy
                            && await pass.PrepareDestructionAsync(stateMove.Source, choiceContext).ConfigureAwait(false);
                        shouldMove = destroyed || stateMove.Independent;
                        if (shouldMove) pass.PrepareReport(stateMove with { Destroy = destroyed });
                    }
                    if (shouldMove && await PrepareMoveAsync(input.Move, choiceContext, input.Stamp).ConfigureAwait(false) is { } ready)
                        together.AddPrepared(ready, input);
                    else batch.DropPayments(input.Position);
                }
                else if (input.Order != 0 && batch.UsesSynchronousChoices)
                    StageSynchronousContribution(input, together, batch);
                else if (await PrepareMoveAsync(input.Move, input.Context, input.Stamp).ConfigureAwait(false) is { } ready)
                    together.AddPrepared(ready, input);
                else
                    batch.DropPayments(input.Position);
            }

            // CR 101.4. A newly discovered entry can belong to an earlier chooser.
            // Merge it with the undispatched choices before asking the next player.
            if (together.RequeueClaimWaiters(together.FinishPreparation(input, pending, i + 1)) is { } contributed)
            {
                for (int j = i + 1; j < pending.Count; j++) contributed.Add(pending[j]);
                pending = Ordered(contributed);
                i = -1;
            }
        }
        ctx.Ct.ThrowIfCancellationRequested();
    }

    // CR 101.4, 614.5, 616.1. Within one seat, let the affected player choose
    // which simultaneous input gets the first opportunity to use a shared one-shot.
    private static async ValueTask<int> ChooseSharedReplacementInput(Preparation input, IReadOnlyList<Preparation> pending,
        int index, ReplacementBus replacements, EntryBatch batch)
    {
        if (input.Chooser is not { } player || pending[index + 1].Chooser != player || !input.IsCurrent
            || replacements.StateCheckOneShots(input.Move.Intent, batch) is not { } effects) return index;
        foreach (var effect in effects)
        {
            List<int>? candidates = null;
            for (var i = index + 1; i < pending.Count && pending[i].Chooser == player; i++)
                if (pending[i].IsCurrent && replacements.StateCheckOneShots(pending[i].Move.Intent, batch)?.Contains(effect) == true)
                    (candidates ??= [index]).Add(i);
            if (candidates is null) continue;
            var ctx = input.Context with { EntryBatch = batch, ReplacementTarget = input.Move.Intent.Card };
            if (ctx.DecisionsOf(player) is not { } decisions) return index;
            var cards = candidates.Select(i => pending[i].Move.Intent.Card).ToArray();
            var question = new ChooseOne<ICard>(player, new DecisionContext(DecisionReason.ReplacementOrder,
                $"Which object should get the first opportunity to use {ReplacementBus.SourceName(effect)}?")
                { View = ctx.Game?.AsSeenBy(player) }, cards);
            var offer = cards.Select(card => (object)new SbaObject(card)).Prepend(effect).ToArray();
            var response = await EntryBatch.Ask(decisions, question, offer, ctx.Ct).ConfigureAwait(false);
            return candidates[Array.IndexOf(cards, response)];
        }
        return index;
    }

    /// <summary>
    /// Run <paramref name="after"/> once the moves of the open simultaneous move
    /// have been made and announced (at once when none is open): what an effect
    /// does or announces "after" its cards moved (a sacrifice's
    /// <c>PermanentSacrificedEvent</c>, a state-based action's report).
    /// </summary>
    internal void AfterTheseMoves(Action after)
    {
        ArgumentNullException.ThrowIfNull(after);
        if (_simultaneous is { } open) open.After(after);
        else after();
    }

    /// <summary>CR 603.2c — the discards of the open simultaneous move, announced together after its moves
    /// (<see cref="AfterTheseMoves"/>). Null when none is open: a discard alone is its own event.</summary>
    internal DiscardBatchBuilder? JoinDiscards()
    {
        if (_simultaneous is not { } open) return null;
        if (open.Discards is not null) return open.Discards;
        var discards = open.Discards = new DiscardBatchBuilder();
        open.After(discards.Publish);
        return discards;
    }

    /// <summary>
    /// CR 400.7, 704.3 — <paramref name="card"/> is already moving in the open
    /// simultaneous move: a second move of it (a creature that is both a
    /// legend-rule loser and destroyed) is not made, and its replacements are
    /// not offered again, so a replacement with a side effect ("exile it
    /// instead and create a token") or a choice is applied once.
    /// </summary>
    private bool AlreadyMovingTogether(ICard card) =>
        _simultaneous?.Holds(card) == true || ActiveFaceDownReservation(card) is not null;

    // CR 614.6, 701.40a. A raw zone write has no enclosing input that can own the reservation.
    internal static bool BlocksUnownedZoneWrite(ICard card) =>
        card is Card { IsCommitting: false } concrete
        && (IsLiftedLibraryCast(concrete)
            || concrete.Owner?.Game?.Services.Zones.ActiveFaceDownReservation(card) is not null);

    internal bool CanEnlistMove(ICard card, bool requiresOwnedReservation = false) =>
        _simultaneous is { Batch: not null } scope
        && (ActiveFaceDownReservation(card) is { } held ? ReferenceEquals(held.Scope, scope) : !requiresOwnedReservation);

    // A staged entry can outlive both preparation and the ambient move scope.
    // An unrelated move can run during that wait, including during the commit callback.
    private readonly record struct MoveClaim(SimultaneousScope Scope, ZoneMoveIntent Input, ObjectRef Source, int Index, int Order)
    {
        public EntryBatch.Position Position => new(Index, Order);
        public bool ProtectsSource { get; init; }
        public ZoneMoveIntent? Prepared { get; init; }
        public Action? RestoreFallbackCopy { get; init; }
    }
    private Dictionary<Card, MoveClaim>? _faceDownReservations;

    private MoveClaim? ActiveFaceDownReservation(ICard proposed) =>
        _faceDownReservations is { Count: > 0 } held && MoveIdentity(proposed) is Card card
        && held.TryGetValue(card, out var reservation) && card.Ref == reservation.Source ? reservation : null;

    // CR 400.7, 701.40a. An entry proposal and its original card identify the same move.
    private static ICard MoveIdentity(ICard card) =>
        card is ManifestedCreature { Zone: not (ZoneType.Battlefield or ZoneType.Stack) } entrant
            ? entrant.UnderlyingCard
            : card;

    private static bool IsCurrentMove(ICard card, ZoneType from, ObjectRef? expected) =>
        card.Zone == from && card is not Card { HasLeftTheGame: true }
        && (expected is null || MoveIdentity(card) is Card { HasLeftTheGame: false } source
            && source.Zone == from && source.Ref == expected);

    /// <summary>CR 603.10a — read before any part of the move.</summary>
    private static MoveLki CaptureLki(ICard card, ZoneType fromZone)
    {
        var (types, subtypes) = fromZone is ZoneType.Battlefield or ZoneType.Graveyard
            ? LkiCharacteristics(card) : (null, null);
        return new MoveLki(
            card.Controller,
            types,
            subtypes,
            card is Card { IsExiledFaceDown: true },
            FaceDownBeforeTheMove(card),
            card is Permanent { IsToken: true },
            card.Owner?.Game?.ObserveCard?.Invoke(card, fromZone));
    }

    /// <summary>CR 701.21a, 111.7 — the sacrifice a move is, read from what the
    /// game knew before it: the sacrificing player is the permanent's controller
    /// (CR 701.21a) and a token is one though it is gone from the graveyard
    /// as soon as it lands. Null for a move that is no sacrifice.</summary>
    private static PermanentSacrificedEvent? SacrificeOf(ZoneMoveIntent intent, ZoneType from, ICard moved, MoveLki lki) =>
        intent.Sacrificed && from == ZoneType.Battlefield && (lki.Controller ?? moved.Owner) is { } sacrificing
            ? new PermanentSacrificedEvent(moved, sacrificing, lki.WasToken) { Cause = intent.SacrificeCause }
            : null;

    private static Announcement Occurrence(PendingMove move) =>
        Occurrence(move.Card, move.From, move.Intent.ToZone, move.Intent, move.IsReversal);

    private static Announcement Occurrence(ICard card, ZoneType from, ZoneType to,
        ZoneMoveIntent? intent = null, bool isReversal = false)
    {
        var lki = CaptureLki(card, from);
        var moved = new CardMovedEvent(card, from, to, lki.Controller, lki.LeftFaceDownExile)
        {
            Departure = lki.Departure,
            LkiGoaders = from == ZoneType.Battlefield && to != ZoneType.Battlefield && card is Permanent permanent
                ? Game.Game.GoadersOf(permanent) : 0,
            DepartingObject = (card as Card)?.Ref,
            RevealedCard = intent is not null && from != to
                && (card is ManifestedCreature { IsFaceDown: true } && from == ZoneType.Battlefield
                    || card is Card { BackFaceOf: not null } && to is not (ZoneType.Battlefield or ZoneType.Stack))
                ? StandsFor(card) : null,
            LkiCardTypes = lki.Types,
            LkiSubtypes = lki.Subtypes,
            LeftFaceDown = lki.LeftFaceDown,
            IsReversal = isReversal,
            FaceDownReveal = !isReversal && from != to && to != ZoneType.Battlefield
                ? RevealFaceDown(card, from, lki.LeftFaceDown) : null,
            CastX = to == ZoneType.Battlefield ? intent?.CastX : null,
            PutWith = to == ZoneType.Battlefield ? intent?.PutWith : null,
        };
        var sacrifice = intent is null ? null : SacrificeOf(intent, from, card, lki);
        if (sacrifice is not null) sacrifice.Move = moved;
        moved.Sacrifice = sacrifice;
        var stackPower = intent is not null && from == ZoneType.Stack && to != from && card is Card spell
            ? spell.CaptureStackPower() : null;
        return new Announcement(moved, [], sacrifice, StackPower: stackPower);
    }

    // CR 603.10a. All replacements, refusals and attachment choices have settled.
    private void MatchDepartures(IReadOnlyList<Announcement> announcements)
    {
        if (announcements.Count == 0) return;
        if (announcements.Count > 1 || announcements[0].Sacrifice is not null)
        {
            var moves = new CardMovedEvent[announcements.Count];
            for (int i = 0; i < moves.Length; i++) moves[i] = announcements[i].Moved;
            var batch = new SimultaneousMoves(moves);
            foreach (var move in moves) move.Simultaneous = batch;
            Triggers?.MatchDepartures(moves);
        }
        else if (Triggers is { } triggers) triggers.MatchDepartures([announcements[0].Moved]);
    }

    // Every type is read before any count is written: the entrants are judged on one board (CR 613). A token, a copy
    // and a face-down permanent enter; phasing in is no zone change and does not come here.
    private static void RecordNonlandEntries(IReadOnlyList<Announcement> announcements)
    {
        List<Player>? entered = null;
        Game.Game? game = null;
        foreach (var announcement in announcements)
        {
            var move = announcement.Moved;
            if (move.ToZone != ZoneType.Battlefield || move.FromZone == ZoneType.Battlefield
                || move.ArrivedCard is not Permanent { Controller: { Game: { } seated } controller } permanent) continue;
            if (CurrentCharacteristics.IsCreatureOnBattlefield(permanent))
                seated.Services.TurnState.RecordCreatureEntry(controller, permanent.Ref);
            if (CurrentCharacteristics.HasType(permanent, CardType.Land)) continue;
            game = seated;
            (entered ??= new(announcements.Count)).Add(controller);
        }
        if (entered is null) return;
        foreach (var controller in entered) game!.Services.TurnState.RecordNonlandEntry(controller);
        game!.Services.Effects.Invalidate();
    }

    // CR 506.4 — at once, not at the next state-based actions: a permanent that this event stops from being a
    // creature (a god losing devotion, an Aura that animated it leaving) is out of combat for the rest of the
    // resolution or payment, also when a later instruction makes it a creature again.
    private static void ReconcileCombat(IReadOnlyList<Announcement> announcements)
    {
        for (var i = 0; i < announcements.Count; i++)
        {
            var move = announcements[i].Moved;
            if (move.FromZone != ZoneType.Battlefield && move.ToZone != ZoneType.Battlefield) continue;
            (move.Card as Card)?.Owner?.Game?.Combat?.ReconcileCombatants();
            return;
        }
    }

    private void AnnounceTogether(IReadOnlyList<Announcement> announcements)
    {
        if (announcements.Count == 0) return;

        // CR 603.6a, 707.5 — reconcile grants once on the new board before any
        // arrival is read. This also drops temporary copied abilities from
        // the objects that left, even when the batch has no battlefield entry.
        ContinuousEffectsService? effects = null;
        Game.Game? enteredGame = null;
        foreach (var announcement in announcements)
        {
            var move = announcement.Moved;
            if (move.Card is not Permanent permanent) continue;
            if (move.ToZone == ZoneType.Battlefield)
            {
                effects = permanent.ActiveEffects;
                enteredGame = permanent.Controller?.Game;
                if (effects is not null) break;
            }
            else if (Triggers is not null && move.LeavesBattlefield) effects ??= permanent.ActiveEffects;
        }
        // Before the grants are reconciled and any arrival is matched, so that a permanent whose own entry completes
        // a count sees it (CR 603.4, 603.6a).
        RecordNonlandEntries(announcements);
        effects?.SyncAbilityGrants();
        if (enteredGame is not null) Keywords.DayboundNightbound.Reconcile(enteredGame);
        ReconcileCombat(announcements);

        // CR 506.3a, 613. The entrants' own statics and other entries in this
        // event now apply. Keep the identity captured before any notifications.
        foreach (var occurrence in announcements)
        {
            if (occurrence.Entry is not { } entry) continue;
            entry.Notify(entry.Entrant, entry.Reference);
            if (entry.Entrant.Zone == ZoneType.Battlefield && TrackedObject.StillNames(entry.Entrant, entry.Reference))
                occurrence.Moved.Arrival = entry.Entrant.Owner?.Game?.ObserveCard?.Invoke(entry.Entrant, ZoneType.Battlefield);
        }

        // CR 603.6a/c. Every arrival and its grants exist before the first
        // ordinary predicate runs. Publish each retained match with its actual move.
        if (Triggers is { } triggers)
        {
            foreach (var occurrence in announcements) triggers.RegisterArrival(occurrence.Moved);
            effects?.CheckStateTriggers();
            foreach (var occurrence in announcements) triggers.MatchArrivals(occurrence.Moved, occurrence.Sacrifice);
            triggers.ChooseDelayedOccurrences(announcements);
        }

        try
        {
            foreach (var announcement in announcements) Announce(announcement);
            // CR 701.21a — each sacrifice, after every move of the event has been
            // announced and before the event is closed, so the abilities of the
            // permanents that left (a Mayhem Devil sacrificed with the rest) still
            // look back at it.
            foreach (var announcement in announcements)
            {
                if (announcement.Sacrifice is not { } sacrifice) continue;
                _eventBus?.Publish(sacrifice);
            }
            if (announcements[0].Moved.Simultaneous is { } batch)
                _eventBus?.Publish(new CardsMovedTogetherEvent(batch));
        }
        finally
        {
            foreach (var announcement in announcements)
            {
                announcement.Moved.Matches = null;
                announcement.Moved.MatchedBy = null;
            }
        }
    }

    /// <summary>The moves of one simultaneous event, made when it is disposed.</summary>
    private sealed class SimultaneousScope(ZoneService zones, Action? beforeCommit = null, EntryBatch? batch = null,
        ResolutionContext? ctx = null, MoveReports? reports = null, Action<bool>? commitWrites = null) : IDisposable
    {
        // An entry choice can be made in APNAP order while announcements retain the
        // instruction's order. A replacement contributes moves at the same index.
        private readonly record struct Entry(PendingMove Move, int Index, int Order, Targeting.HeldTarget? Host)
        {
            public EntryBatch.Position Position => new(Index, Order);
            public bool IsCurrent => Move.IsCurrent && !RefusedForALeaver(Move.Card, Move.Intent.ToZone, Move.Intent.Controller);
        }
        private Entry? _first;
        private List<Entry>? _moves;
        // The one placement order: cards in their owner's chosen order, or the seat whose arrivals are randomized.
        private object? _libraryOrder;
        private HashSet<ICard>? _moving;
        public int InstructionIndex { get; set; }

        public EntryBatch? Batch => batch;
        public DiscardBatchBuilder? Discards { get; set; }
        public ResolutionContext? Context => ctx;
        private sealed record Contribution(IReadOnlyList<PlannedMove> Moves, ObjectRef?[] Stamps,
            ResolutionContext Context, EntryBatch.Position Parent, int First, Action? Prepared)
        {
            public bool Retained { get; set; }
            public Preparation Member(int i, ResolutionContext context) =>
                new(Moves[i], Stamps[i], context, Parent.Instruction, First + i);
        }
        private sealed class StagedMoves
        {
            public List<Contribution> Groups { get; } = [];
            public int Scheduled { get; set; }
            public Dictionary<Card, MoveClaim>? Claims { get; set; }
            public List<Preparation>? Deferred { get; set; }
            public List<Preparation>? WaitingForProducers { get; set; }
        }
        private StagedMoves? _staged;

        // CR 614.6. A replacement can add objects whose own entry choices cannot be known
        // by the original producer. Prepare those inputs on the same board before matching.
        public void Include(IReadOnlyList<PlannedMove> moves, ResolutionContext ctx, Action? prepared, bool synchronous = false,
            IReadOnlyCollection<Player>? faceDownLookers = null, ObjectRef? singleOrigin = null)
        {
            var parent = Batch!.Preparing;
            var stamps = new ObjectRef?[moves.Count];
            for (var i = 0; i < moves.Count; i++)
            {
                var physical = MoveIdentity(moves[i].Intent.Card);
                Batch.ValidateContribution(physical);
                stamps[i] = singleOrigin ?? (physical as Card)?.Ref;
            }
            var first = Batch.AddContributions(parent.Contribution, Math.Max(1, moves.Count), synchronous, faceDownLookers);
            var input = new Contribution(moves, stamps, ctx, parent, first, prepared);
            void Enlist(SimultaneousScope scope)
            {
                for (var i = 0; i < input.Moves.Count; i++)
                    scope.ConsiderClaim(input.Member(i, input.Context), input, i);
                (scope._staged ??= new()).Groups.Add(input);
            }
            Enlist(this);
            Batch.Recording?.RecordMove(() => Enlist(zones._simultaneous!), () => input.Retained = true);
        }

        public List<Preparation>? TakeNewInputs()
        {
            if (_staged is not { } staged || staged.Scheduled == staged.Groups.Count) return null;
            var pending = new List<Preparation>();
            for (; staged.Scheduled < staged.Groups.Count; staged.Scheduled++)
            {
                var group = staged.Groups[staged.Scheduled];
                var context = group.Context with { EntryBatch = Batch };
                for (int i = 0; i < group.Moves.Count; i++)
                    pending.Add(group.Member(i, context));
            }
            return pending;
        }

        public void ReserveInitial(List<Preparation> inputs)
        {
            foreach (var input in inputs)
                if (ProposesFaceDownEntry(input)) ConsiderClaim(input);
        }

        private static bool ProposesFaceDownEntry(Preparation input) =>
            input.Move.Intent is { ToZone: ZoneType.Battlefield, Card: ManifestedCreature } intent
            && !ReferenceEquals(MoveIdentity(intent.Card), intent.Card);

        private void ConsiderClaim(Preparation input, Contribution? group = null, int member = 0)
        {
            var intent = input.Move.Intent;
            if (MoveIdentity(intent.Card) is not Card card
                || input.Stamp is not { } stamp || !input.IsCurrent) return;

            // APNAP orders the preparation, not the inputs of the instruction. A
            // staged earlier move can own this card even if it has yet to be prepared.
            var owner = input;
            var held = ClaimOf(card);
            if (held is { } foreign && !ReferenceEquals(foreign.Scope, this)) return;
            var competes = held is not null;
            var protects = ProposesFaceDownEntry(input) || held is { ProtectsSource: true };
            var (waiting, next) = zones._awaitedPreparation;
            if (waiting is not null)
            {
                for (var i = next; i < waiting.Count; i++)
                {
                    var other = waiting[i];
                    Consider(other);
                }
            }
            if (_staged is { } staged)
            {
                for (var i = staged.Scheduled; i < staged.Groups.Count; i++)
                    for (var j = 0; j < staged.Groups[i].Moves.Count; j++)
                        Consider(staged.Groups[i].Member(j, staged.Groups[i].Context));
                if (staged.WaitingForProducers is { } waiters)
                    foreach (var waitingInput in waiters) Consider(waitingInput);
            }
            if (group is not null)
                for (var i = 0; i < member; i++)
                    Consider(group.Member(i, group.Context));

            if (held is { } previous && !Precedes(owner.Position, previous.Position))
            {
                if (protects && !previous.ProtectsSource)
                    StoreClaim(card, previous with { ProtectsSource = true });
                return;
            }

            // APNAP may already have prepared the competing card. Its choices remain
            // available until an earlier proposal is accepted or rejected.
            if (AcceptedMove(card) is { } accepted)
            {
                if (!Precedes(owner.Position, accepted.Position))
                {
                    ReserveAccepted(card, accepted, stamp, protects);
                    return;
                }
                Batch!.SuspendPayments(accepted.Position, suspended: true);
                competes = true;
            }
            if (competes || protects)
                StoreClaim(card, new(this, owner.Move.Intent, stamp, owner.Index, owner.Order)
                    { ProtectsSource = protects, RestoreFallbackCopy = held?.RestoreFallbackCopy });

            void Consider(Preparation other)
            {
                if (other.Position == input.Position || other.Stamp != stamp || !other.IsCurrent
                    || !ReferenceEquals(MoveIdentity(other.Move.Intent.Card), card)) return;
                competes = true;
                protects |= ProposesFaceDownEntry(other);
                if (Precedes(other.Position, owner.Position)) owner = other;
            }
        }

        private bool Precedes(EntryBatch.Position a, EntryBatch.Position b) => Batch!.Compare(a, b) < 0;

        public void ReservePhysical(Card card, ZoneMoveIntent input, ObjectRef source) =>
            StoreClaim(card, new(this, input, source, 0, 0) { ProtectsSource = true });

        private MoveClaim? ClaimOf(ICard proposed)
        {
            if (zones.ActiveFaceDownReservation(proposed) is { } protectedClaim) return protectedClaim;
            return _staged?.Claims is { Count: > 0 } claims && MoveIdentity(proposed) is Card card
                && claims.TryGetValue(card, out var claim) && claim.Source == card.Ref ? claim : null;
        }

        private void StoreClaim(Card card, MoveClaim claim)
        {
            if (claim.ProtectsSource)
            {
                _staged?.Claims?.Remove(card);
                (zones._faceDownReservations ??= new(ReferenceEqualityComparer.Instance))[card] = claim;
            }
            else
            {
                var staged = _staged ??= new();
                (staged.Claims ??= new(ReferenceEqualityComparer.Instance))[card] = claim;
            }
        }

        private void ReserveAccepted(Card card, Entry accepted, ObjectRef source, bool protects)
        {
            ClaimOf(card)?.RestoreFallbackCopy?.Invoke();
            StoreClaim(card, new(this, accepted.Move.Intent, source, accepted.Index, accepted.Order)
                { ProtectsSource = protects, Prepared = accepted.Move.Intent });
            Batch!.SuspendPayments(accepted.Position, suspended: false);
        }

        private Entry? AcceptedMove(Card card)
        {
            if (!Holds(card)) return null;
            if (_moves is null) return _first is { IsCurrent: true } first ? first : null;
            foreach (var entry in _moves)
                if (ReferenceEquals(MoveIdentity(entry.Move.Card), card) && entry.IsCurrent) return entry;
            return null;
        }

        // A producer can announce a child only after a choice, or can cancel
        // and still contribute it. Hold competing later inputs outside the
        // replacement bus until those earlier producers have finished.
        public bool DeferForClaimedContribution(Preparation input, IReadOnlyList<Preparation> pending, int next)
        {
            if (zones._replacements is not { HasMoveContributionClaims: true } bus
                || MoveIdentity(input.Move.Intent.Card) is not Card physical || !MayStillPrepare(input))
                return false;

            for (var i = next; i < pending.Count; i++)
                if (CanPrecedeFrom(pending[i])) return Defer();
            if (_staged is { } staged)
            {
                if (staged.WaitingForProducers is { } waiters)
                    foreach (var waiting in waiters)
                        if (CanPrecedeFrom(waiting)) return Defer();
                if (staged.Deferred is { } deferred)
                    foreach (var waiting in deferred)
                        if (CanPrecedeFrom(waiting)) return Defer();
            }
            return false;

            bool CanPrecedeFrom(Preparation producer) =>
                Precedes(producer.Position, input.Position) && MayStillPrepare(producer)
                && bus.MayContributeMoveOf(producer.Move.Intent, physical);

            bool Defer()
            {
                var state = _staged ??= new();
                (state.WaitingForProducers ??= []).Add(input);
                return true;
            }
        }

        private bool MayStillPrepare(Preparation input)
        {
            if (!input.IsCurrent) return false;
            var card = input.Move.Intent.Card;
            if (ClaimOf(card) is { } held)
                return ReferenceEquals(held.Scope, this)
                    && (held.Prepared is null || Precedes(input.Position, held.Position));
            return MoveIdentity(card) is not Card physical || AcceptedMove(physical) is not { } accepted
                || Precedes(input.Position, accepted.Position);
        }

        public List<Preparation>? RequeueClaimWaiters(List<Preparation>? contributed)
        {
            if (_staged?.WaitingForProducers is not { Count: > 0 } waiters) return contributed;
            _staged.WaitingForProducers = null;
            if (contributed is null) return waiters;
            contributed.AddRange(waiters);
            return contributed;
        }

        public bool SchedulePreparation(Preparation input)
        {
            var status = CheckPreparation(input);
            if (status == PreparationStatus.Deferred)
            {
                var staged = _staged ??= new();
                (staged.Deferred ??= []).Add(input);
            }
            return status == PreparationStatus.Ready;
        }

        private PreparationStatus CheckPreparation(Preparation input)
        {
            var intent = input.Move.Intent;
            if (!input.IsCurrent) return PreparationStatus.Discard;
            if (ClaimOf(intent.Card) is not { } held)
            {
                if (Holds(intent.Card)) return PreparationStatus.Discard;
                if (ProposesFaceDownEntry(input)) ConsiderClaim(input);
                if (ClaimOf(intent.Card) is not { } reserved) return PreparationStatus.Ready;
                held = reserved;
            }
            if (!ReferenceEquals(held.Scope, this)) return PreparationStatus.Discard;
            if (held.Prepared is not null) return PreparationStatus.Deferred;
            if (!ReferenceEquals(held.Input, intent)) return PreparationStatus.Deferred;
            var physical = (Card)MoveIdentity(intent.Card);
            if (held.RestoreFallbackCopy is null && intent.Card is Permanent entrant && AcceptedMove(physical) is { } fallback
                && ReferenceEquals(fallback.Move.Card, entrant) && CopyGifts.RestoreEntryOnRetry(entrant) is { } restoreCopy)
            {
                // Two proposals can prepare different as-enters copies on the
                // same card. Keep the fallback's snapshot outside the new preparation.
                StoreClaim(physical, held with { RestoreFallbackCopy = restoreCopy });
                CopyGifts.AbandonEntry(entrant, keepTokenBuild: true);
            }
            return PreparationStatus.Ready;
        }

        public List<Preparation>? FinishPreparation(Preparation input, IReadOnlyList<Preparation> pending, int nextIndex)
        {
            var contributed = TakeNewInputs();
            var intent = input.Move.Intent;
            if (ClaimOf(intent.Card) is not { Prepared: null } held
                || !ReferenceEquals(held.Scope, this) || !ReferenceEquals(held.Input, intent)) return contributed;

            // Keep the exact source protected while transferring the claim.
            // APNAP can have put earlier choices in the deferred list.
            var card = (Card)MoveIdentity(intent.Card);
            Preparation? successor = null;
            if (contributed is not null)
                foreach (var other in contributed) Consider(other);
            if (_staged?.WaitingForProducers is { } waiters)
                foreach (var other in waiters) Consider(other);
            for (int i = nextIndex; i < pending.Count; i++) Consider(pending[i]);
            if (_staged?.Deferred is { } deferred)
            {
                for (int i = 0; i < deferred.Count; i++)
                {
                    var other = deferred[i];
                    if (!ReferenceEquals(card, MoveIdentity(other.Move.Intent.Card))) continue;
                    deferred.RemoveAt(i--);
                    if (!other.IsCurrent) continue;
                    Consider(other);
                    (contributed ??= []).Add(other);
                }
            }

            if (AcceptedMove(card) is { } fallback
                && (successor is null || !Precedes(successor.Value.Position, fallback.Position)))
                ReserveAccepted(card, fallback, held.Source, held.ProtectsSource);
            else if (successor is { Stamp: { } source } next)
                StoreClaim(card, new(this, next.Move.Intent, source, next.Index, next.Order)
                    { ProtectsSource = held.ProtectsSource, RestoreFallbackCopy = held.RestoreFallbackCopy });
            else
                ReleaseReservation(card, intent);

            return contributed;

            void Consider(Preparation other)
            {
                if (other.Stamp == input.Stamp && ReferenceEquals(card, MoveIdentity(other.Move.Intent.Card))
                    && other.IsCurrent && (successor is not { } earlier || Precedes(other.Position, earlier.Position))) successor = other;
            }
        }

        public void AddPrepared(PreparedMove ready, Preparation input)
        {
            var original = input.Move.Intent;
            if (ClaimOf(original.Card) is { } held
                && ReferenceEquals(held.Scope, this) && ReferenceEquals(held.Input, original))
            {
                var physical = (Card)MoveIdentity(original.Card);
                StoreClaim(physical, held with { Prepared = ready.Move.Intent, RestoreFallbackCopy = null });
                if (Holds(physical))
                {
                    ReplaceAccepted(physical, new(ready.Move with { IsPrepared = true }, input.Index, input.Order, ready.Host));
                    return;
                }
            }
            Add(ready.Move, ready, input.Order);
        }

        private void ReplaceAccepted(Card physical, Entry winner)
        {
            if (_moves is null)
            {
                var prior = _first!.Value;
                _first = winner;
                Discard(prior);
                return;
            }
            for (var i = 0; i < _moves.Count; i++)
            {
                var prior = _moves[i];
                if (!ReferenceEquals(MoveIdentity(prior.Move.Card), physical)) continue;
                _moves[i] = winner;
                if (i == 0) _first = winner;
                Discard(prior);
                return;
            }

            void Discard(Entry prior)
            {
                Batch!.DropPayments(prior.Position);
                if (!ReferenceEquals(prior.Move.Card, winner.Move.Card)) Abandon(prior.Move);
            }
        }

        private bool CanCommit(PendingMove move) =>
            ClaimOf(move.Card) is not { } held
            || ReferenceEquals(held.Scope, this) && ReferenceEquals(held.Prepared, move.Intent);

        public void ReleaseReservation(ICard proposed, ZoneMoveIntent input)
        {
            if (MoveIdentity(proposed) is Card card && ClaimOf(card) is { } held && ReferenceEquals(held.Scope, this)
                && ReferenceEquals(held.Input, input))
                (held.ProtectsSource ? zones._faceDownReservations : _staged?.Claims)?.Remove(card);
        }

        private void ReleasePreparedReservation(PendingMove move)
        {
            if (zones._faceDownReservations is { Count: > 0 } reservations && MoveIdentity(move.Card) is Card card
                && reservations.TryGetValue(card, out var held) && ReferenceEquals(held.Scope, this)
                && ReferenceEquals(held.Prepared, move.Intent))
                reservations.Remove(card);
        }

        private void ReleaseReservations()
        {
            if (zones._faceDownReservations is not { Count: > 0 } reservations) return;
            foreach (var (card, held) in reservations)
                if (ReferenceEquals(held.Scope, this))
                    reservations.Remove(card);
        }

        private List<Action>? _after;
        private List<(Permanent Outgoing, Permanent Incoming)>? _exchanges;

        public void RequireExchange(Permanent outgoing, Permanent incoming) =>
            (_exchanges ??= []).Add((outgoing, incoming));

        // Synchronous scopes include non-move writes in the same SBA pass (CR 704.3).
        // Awaited preparation, including entry payments and retries, precedes the event.
        private readonly ContinuousEffectsService.SimultaneousChange? _writes =
            batch is null ? zones.Triggers?.Layers?.ChangeTogether() : null;
        private bool _closed;

        public void Add(PendingMove move, PreparedMove? ready = null, int order = 0)
        {
            if (Batch?.Recording is { } chain)
            {
                Batch.ValidateContribution(MoveIdentity(move.Card));
                RecordMove(chain, move, ready, order);
            }
            var entry = new Entry(move with { IsPrepared = ready.HasValue }, InstructionIndex, order, ready?.Host);
            if (_first is not { } first)
            {
                _first = entry;
                return;
            }
            // CR 704.3. The first move of a card stands.
            _moving ??= new(ReferenceEqualityComparer.Instance) { MoveIdentity(first.Move.Card) };
            if (_moving.Add(MoveIdentity(move.Card))) (_moves ??= [first]).Add(entry);
        }

        private void RecordMove(EntryBatch.ReplacementChain chain, PendingMove move, PreparedMove? ready, int order)
        {
            var index = InstructionIndex;
            chain.RecordMove(() =>
            {
                var scope = zones._simultaneous!;
                scope.InstructionIndex = index;
                scope.Add(move, ready, order);
            });
        }

        public bool Holds(ICard card)
        {
            var identity = MoveIdentity(card);
            return _moving?.Contains(identity) ?? (_first is { } first && ReferenceEquals(MoveIdentity(first.Move.Card), identity));
        }

        public void Abandon(bool retrying = false)
        {
            ReleaseReservations();
            if (_moves is not null)
                foreach (var entry in _moves) Abandon(entry.Move, retrying);
            else if (_first is { } first) Abandon(first.Move, retrying);
            if (_staged is { } staged)
                foreach (var input in staged.Groups)
                    foreach (var move in input.Moves)
                        if (move.Intent.Card is Permanent permanent && move.Intent.ToZone == ZoneType.Battlefield)
                            CopyGifts.AbandonEntry(permanent, retrying && input.Retained);
        }

        private static void Abandon(PendingMove move, bool retrying = false)
        {
            if (move.Intent.ToZone == ZoneType.Battlefield && move.Card is Permanent permanent)
                CopyGifts.AbandonEntry(permanent, retrying);
        }

        public void OrderLibraryArrivalsRandomlyFor(Player owner) => _libraryOrder = owner;

        // CR 400.6, 401.4, 614.6. A replacement can divert a card, e.g. a commander
        // (CR 903.9b). Keep the private answer separate from the public event order.
        public async ValueTask ChooseLibraryOrderAsync(ResolutionContext resolution, int? index)
        {
            if (_moves is not { Count: > 1 }) return;
            var orders = _moves.Where(e => e.Order == 0 && e.Move.Intent.ToZone == ZoneType.Library && e.IsCurrent)
                .Select(e => e.Move.Card).Where(card => card.Owner is not null).GroupBy(card => card.Owner!)
                .Where(group => group.Count() > 1).ToDictionary(group => group.Key, group => (IReadOnlyList<ICard>)group.ToArray());
            if (orders.Count == 0) return;
            var prompt = index switch
            {
                null => "Order the cards put on the bottom of your library",
                0 => "Order the cards put on the top of your library",
                _ => "Order the cards put into your library",
            };
            var game = _moves[0].Move.Card.Owner?.Game;
            var players = game?.Players ?? orders.Keys.ToArray();
            var answers = await resolution.Decisions.AskInApnapOrder<IReadOnlyList<ICard>>(players, game?.Services.Effects.ActivePlayer,
                (owner, _) =>
                orders.TryGetValue(owner, out var cards) && resolution.DecisionsOf(owner) is not null
                    ? new ChooseOrder<ICard>(owner, new DecisionContext(DecisionReason.ReorderLibrary, prompt)
                    {
                        View = resolution.Game,
                        Intent = BotIntent.LibraryReorder,
                    }, cards)
                    : null, resolution.Ct).ConfigureAwait(false);
            foreach (var answer in answers) orders[answer.Player] = answer.Answer;
            _libraryOrder = orders.Values.ToList();
        }

        private PreparedMove? Prepare(Entry entry)
        {
            var move = entry.Move;
            return IsReadyToCommit(move)
                ? move.IsPrepared ? new PreparedMove(move, entry.Host) : zones.Prepare(move)
                : null;
        }

        private bool IsReadyToCommit(PendingMove move)
        {
            if (move.IsCurrent && !RefusedForALeaver(move.Card, move.Intent.ToZone, move.Intent.Controller)
                && move.EntryAllowed?.Invoke(move.Card) != false && (Batch is null || CanCommit(move))) return true;
            if (Batch is not null) ReleasePreparedReservation(move);
            Abandon(move);
            return false;
        }

        // CR 508.4. A choice about how an object enters uses the replacement-adjusted move before it commits.
        public IReadOnlyList<NewEntry> EntriesForChoices()
        {
            var result = new List<NewEntry>();
            if (_moves is not null)
                foreach (var entry in _moves) Add(entry.Move);
            else if (_first is { } only) Add(only.Move);
            return result;

            void Add(PendingMove move)
            {
                if (move.Intent is { ToZone: ZoneType.Battlefield, Controller: { } controller }
                    && move.Card is Card card && move.IsCurrent && !RefusedForALeaver(card, ZoneType.Battlefield, controller)
                    && move.EntryAllowed?.Invoke(card) != false)
                    result.Add(new(card, controller));
            }
        }

        public void After(Action after)
        {
            (_after ??= []).Add(after);
            Batch?.Recording?.RecordMove(() => zones._simultaneous!.After(after));
        }

        private void RunPreparedCallback()
        {
            try
            {
                beforeCommit?.Invoke();
                if (HasContributedCallback)
                    foreach (var contribution in _staged!.Groups.Where(item => item.Prepared is not null)
                                 .OrderBy(item => new EntryBatch.Position(item.Parent.Instruction, item.First),
                                     Comparer<EntryBatch.Position>.Create(Batch!.Compare)))
                        contribution.Prepared!();
            }
            catch
            {
                Abandon();
                throw;
            }
        }

        private bool HasContributedCallback => _staged?.Groups.Exists(item => item.Prepared is not null) == true;
        private bool HasPreparedCallback => beforeCommit is not null || HasContributedCallback;

        // A reporting instruction that also arranges cards needs the just-placed objects
        // before zone callbacks can move them again (CR 400.7).
        private bool ReportsAfterPlacement => reports is { } report
            && (beforeCommit is not null || report.Placed is not null);

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            // Moves the announcements cause are events of their own.
            zones._simultaneous = null;

            // CR 603.10, 611.2b. Keep the departure matches made on the old board.
            // Settle all writes before registering and matching ordinary arrivals.
            IReadOnlyList<Announcement>? made = null;
            try
            {
                using (_writes)
                {
                    if (_moves is not null)
                        made = CommitTogether(_staged is null
                            ? _moves.OrderBy(entry => entry.Index).ToList()
                            : _moves.OrderBy(entry => entry.Position, Comparer<EntryBatch.Position>.Create(Batch!.Compare)).ToList());
                    else if (_first is { } single && (_exchanges is not null || commitWrites is not null || ReportsAfterPlacement))
                        made = CommitTogether([single]);
                    else
                    {
                        var prepared = _first is { } only ? Prepare(only) : null;
                        RunPreparedCallback();
                        if (prepared is { } ready && (!HasPreparedCallback || IsReadyToCommit(ready.Move)))
                        {
                            using var writes = Batch is not null ? zones.Triggers?.Layers?.ChangeTogether() : null;
                            made = zones.CommitOne(ready);
                            ReportCommitted(_first!.Value, made[0]);
                        }
                        commitWrites?.Invoke(false);
                    }
                }
            }
            finally { ReleaseReservations(); }
            if (made is not null) zones.AnnounceTogether(made);
            if (_after is not null)
                foreach (var after in _after) after();
        }

        private List<Announcement> CommitTogether(List<Entry> moves)
        {
            var made = new List<Announcement>(moves.Count);
            // Rule 101.4, 303.4f. Decide every attachment in APNAP order against
            // the same board. Preserve the caller's order of move notifications.
            var order = moves[0].Move.Card.Owner?.Game;
            var choices = order is null ? moves : ApnapOrdering.By(moves,
                e => e.Move.Intent.Controller ?? e.Move.Card.Owner, order.Players, order.Services.Effects.ActivePlayer);
            var prepared = new Dictionary<ICard, PreparedMove>(ReferenceEqualityComparer.Instance);
            foreach (var entry in choices)
                if (Prepare(entry) is { } ready) prepared.Add(entry.Move.Card, ready);

            // The prepared instruction can cause another event before these writes.
            // Only the original incarnations surviving that event can be matched.
            RunPreparedCallback();
            var entering = false;
            var randomLibraryOrderFor = _libraryOrder as Player;
            var notifyAfterPlacement = _libraryOrder is not null || commitWrites is not null || ReportsAfterPlacement;
            foreach (var entry in moves)
            {
                if (!prepared.TryGetValue(entry.Move.Card, out var ready)) continue;
                if ((HasPreparedCallback || Batch is not null) && !IsReadyToCommit(ready.Move))
                {
                    prepared.Remove(entry.Move.Card);
                    continue;
                }
                ready = EnterAsTheCardItself(ResolveFaceDownRedirect(ready));
                prepared[entry.Move.Card] = ready;
                entering |= ready.Move.Intent.ToZone == ZoneType.Battlefield;
                // CR 400.7, 614.6. A notification can draw or otherwise change the
                // source list of a contributed move. Finish all writes before notifying.
                notifyAfterPlacement |= entry.Order != 0 || zones.NeedsPlacedNotification(ready.Move);
            }
            foreach (var (outgoing, incoming) in _exchanges ?? [])
            {
                if (prepared.TryGetValue(outgoing, out var leave) && leave.Move.Intent.ToZone == ZoneType.Hand
                    && prepared.TryGetValue(incoming, out var enter) && enter.Move.Intent.ToZone == ZoneType.Battlefield) continue;
                prepared.Remove(outgoing);
                prepared.Remove(incoming);
                CopyGifts.AbandonEntry(incoming);
            }

            using var writes = Batch is not null ? zones.Triggers?.Layers?.ChangeTogether() : null;
            // CR 613.7m — objects that enter together are stamped in APNAP order.
            using (entering && prepared.Count > 1
                       ? Majik.Core.Game.TimestampAuthority.For(moves[0].Move.Card).Together()
                       : null)
            {
                // CR 603.10a, 608.2h. Freeze the body and copiable values only once
                // every replacement and choice has settled, on the same board as the matches.
                List<ICard>? randomArrivals = randomLibraryOrderFor is null ? null : [];
                List<PendingMove>? notifications = null;
                Dictionary<ICard, (Card Card, ZoneType From)>? revealed = null;
                try
                {
                    foreach (var entry in moves)
                    {
                        var move = entry.Move;
                        if (!prepared.TryGetValue(move.Card, out var ready)) continue;
                        made.Add(Occurrence(ready.Move));
                        if (made[^1].Moved.LeavesBattlefield && move.Card is Permanent permanent)
                            permanent.HoldAsItLeaves(holdLinks: commitWrites is not null);
                    }
                    zones.MatchDepartures(made);
                    int index = 0;
                    foreach (var entry in moves)
                    {
                        var move = entry.Move;
                        if (!prepared.TryGetValue(move.Card, out var ready)) continue;
                        var defer = notifyAfterPlacement || ready.Move.Intent.ToZone == ZoneType.Battlefield
                            && move.From != ZoneType.Battlefield && move.Card is Card;
                        if (defer)
                        {
                            (notifications ??= []).Add(ready.Move);
                            if (made[index].Moved.RevealedCard is Card source)
                                (revealed ??= new(ReferenceEqualityComparer.Instance))[ready.Move.Card] = (source, source.Zone);
                        }
                        made[index] = zones.Commit(ready, made[index], deferNotification: defer);
                        ReportCommitted(entry, made[index]);
                        if (randomArrivals is not null && entry.Order == 0
                            && made[index].Moved is { ToZone: ZoneType.Library, ArrivedCard: var arrival }
                            && ReferenceEquals(arrival.Owner, randomLibraryOrderFor))
                            randomArrivals.Add(arrival);
                        index++;
                    }
                }
                catch
                {
                    foreach (var occurrence in made)
                        if (occurrence.Moved.LeavesBattlefield && occurrence.Moved.DepartedCard is Permanent permanent)
                            permanent.ReleaseAsItLeaves();
                    throw;
                }
                if (_libraryOrder is List<IReadOnlyList<ICard>> orders)
                    foreach (var chosen in orders)
                        if (chosen.Count > 1 && chosen[0].Owner?.Zones.Library is Zone library)
                            library.OrderArrivals(chosen.Where(prepared.ContainsKey).ToList());
                if (randomArrivals is { Count: > 1 } && randomLibraryOrderFor is { Zones.Library: Zone bottom })
                {
                    GameRandomRegistry.ForOrder(randomLibraryOrderFor).Shuffle(randomArrivals);
                    bottom.OrderArrivals(randomArrivals);
                }
                commitWrites?.Invoke(made.Exists(static move => move.Moved.FromZone != move.Moved.ToZone));
                if (reports is { Placed: { } placed } report) placed(report.Committed);
                if (notifications is not null)
                    foreach (var entry in notifications)
                        zones.NotifyCommittedMove(entry, revealed is not null && revealed.TryGetValue(entry.Card, out var source) ? source : null);
            }

            return made;
        }

        private void ReportCommitted(Entry entry, Announcement committed)
        {
            if (reports is not { } report || entry.Order != 0) return;
            var moved = committed.Moved;
            if (moved.FromZone == moved.ToZone || moved.DepartingObject is not { } original
                || original != report.Originals[entry.Index]
                || !ReferenceEquals(MoveIdentity(entry.Move.Card), MoveIdentity(entry.Move.Intent.Card))) return;
            report.Committed.Add(new CommittedZoneMove(original, moved.FromZone, moved.ToZone, committed.Result,
                moved.LeavesBattlefield ? moved.LkiController : null,
                moved.LeavesBattlefield && moved.LkiCardTypes?.Contains(CardType.Creature) == true)
            {
                Rebounded = entry.Move.Intent is Spells.SpellResolutionMove { Rebounded: true },
            });
        }
    }

    private sealed class Joined : IDisposable
    {
        public static readonly Joined Instance = new();
        public void Dispose() { }
    }
}
