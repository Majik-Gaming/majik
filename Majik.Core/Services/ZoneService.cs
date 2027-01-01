using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Domain.Exceptions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Zones;

namespace Majik.Core.Services;

/// <summary>
/// Domain service for managing zone operations.
/// Handles card movement between zones with proper validation.
///
/// When a <see cref="ReplacementBus"/> is supplied, every move builds a
/// <see cref="ZoneMoveIntent"/> and pushes it through the bus first;
/// replacements can mutate the destination, force "enters tapped", or
/// cancel the move entirely (CR 614).
/// </summary>
public partial class ZoneService
{
    private readonly IEventBus? _eventBus;
    private readonly ReplacementBus? _replacements;
    private HashSet<Guid>? _announcedFaceDownReveals;
    internal TriggerManager? Triggers { get => field ?? (_eventBus as EventBus)?.ZoneTriggers; init; }

    public ZoneService(IEventBus? eventBus = null, ReplacementBus? replacements = null)
    {
        _eventBus = eventBus;
        _replacements = replacements;
    }

    /// <summary>
    /// The attached <see cref="ReplacementBus"/>, or <c>null</c> when the
    /// service was constructed without one. Exposed so token-creation
    /// helpers (<see cref="Majik.Core.Tokens.TokenFactory"/>) can reach
    /// the same bus the zone service routes ETB intents through without
    /// requiring every caller to thread the bus alongside the
    /// <see cref="ZoneService"/> they already pass.
    /// </summary>
    public ReplacementBus? Replacements => _replacements;

    /// <summary>
    /// Move a card from one zone to another (synchronous path). Routes the
    /// would-move through <see cref="ReplacementBus.Apply{TIntent}"/>, which
    /// drives every applicable replacement on its synchronous path. Prompting
    /// replacements (shock land, Mox Diamond) thus fall back to their
    /// no-context posture here; callers that hold a live
    /// <see cref="Majik.Core.Abilities.ResolutionContext"/> (the async stack-
    /// resolution path) should prefer <see cref="MoveCardAsync"/> so those
    /// replacements <c>await</c> the agent instead of bridging sync-over-async.
    /// </summary>
    /// <param name="card">The card to move.</param>
    /// <param name="fromZone">The zone it is in.</param>
    /// <param name="toZone">The zone it goes to.</param>
    /// <param name="controller">Who controls it on the battlefield.</param>
    /// <param name="entersTapped">CR 110.5b — "put onto the battlefield tapped":
    /// the status it enters with, which replacements may change (CR 614.1d). It
    /// never becomes tapped (CR 603.2e).</param>
    public void MoveCard(ICard card, ZoneType fromZone, ZoneType toZone, Player? controller = null, bool entersTapped = false, AuraEntry? auraEntry = null) =>
        ApplyMove(new ZoneMove(Revealed(card), toZone, controller, entersTapped) { AuraEntry = auraEntry }, fromZone);

    /// <summary>
    /// CR 701.21a — sacrifice <paramref name="card"/>: it moves from the battlefield
    /// to its owner's graveyard like any move (replacements apply, a sacrifice
    /// is no destroy), and the move announces the sacrifice itself
    /// (<see cref="PermanentSacrificedEvent"/>, with its sacrificing player and
    /// token-ness read before the move), inside the event of the move and so
    /// where the abilities of what left look back at it (CR 603.10a, #5344).
    /// Nothing happens to a card that is not on the battlefield.
    /// </summary>
    internal void Sacrifice(ICard card, Player? payer = null, SacrificeCause cause = default)
    {
        ArgumentNullException.ThrowIfNull(card);
        if (!SacrificeChoice.CanSacrifice(payer ?? card.Controller ?? card.Owner, card, cause)) return;
        ApplyMove(SacrificeMove(Revealed(card), cause), ZoneType.Battlefield);
    }

    /// <summary>CR 701.21a, 109.5 - the resolving ability's controller sacrifices <paramref name="cards"/>,
    /// those of them they control, as one event.</summary>
    internal ValueTask<bool> SacrificeAsync(IReadOnlyList<ICard> cards, ResolutionContext ctx)
    {
        ArgumentNullException.ThrowIfNull(cards);
        ArgumentNullException.ThrowIfNull(ctx);
        // An effect run outside any stack object has no "you" (ResolutionContext.Legacy): the card's own holder.
        var you = (Player?)ctx.Controller;
        return SacrificeAsync(cards.Select(card => (you ?? card.Controller ?? card.Owner, card)), ctx);
    }

    /// <summary>CR 701.21a, 610.3 - each card is sacrificed by the player named with it ("you", "that
    /// player", "its controller", "each player"), as one event, and the returns it causes are made. A card
    /// that player does not control and one not on the battlefield are not sacrificed. Which object "it" is
    /// (CR 400.7) is the caller's to say: a card that came back is a new object, and one a player may still
    /// choose for "sacrifice a creature". Returns whether anything was.</summary>
    internal async ValueTask<bool> SacrificeAsync(IEnumerable<(Player? By, ICard Card)> named, ResolutionContext ctx)
    {
        var cause = new SacrificeCause(ctx.SourceCard ?? ctx.Source, IsCost: false);
        var moves = named
            .Where(n => SacrificeChoice.CanSacrifice(n.By, n.Card, cause))
            .Select(n => SacrificeMove(n.Card, cause))
            .ToArray();
        if (moves.Length == 0) return false;
        await MoveCardsToAsync(moves, ctx).ConfigureAwait(false);
        return true;
    }

    // CR 118.12, 400.7j, 608.2h: the paid instruction may name the resulting object.
    internal static ValueTask<IReadOnlyList<CommittedZoneMove>> SacrificeForPaymentAsync(SacrificePayment payment,
        IReadOnlyList<Card> cards, ImmutableArray<PaidObject> snapshots, ResolutionContext ctx)
    {
        var zones = payment.Payer.Game?.Services.Zones ?? ZoneServiceRegistry.Get(payment.Payer)
            ?? Game.GameBuilder.BuildDetached().Services.Zones;
        if (cards.Count == 1)
            return zones.MoveCardsReportingAsync([SacrificeMove(cards[0], payment.Cause) with { ExpectedObject = snapshots[0].Object }], ctx);

        var moves = new ZoneMove[cards.Count];
        for (var i = 0; i < moves.Length; i++)
            moves[i] = SacrificeMove(cards[i], payment.Cause) with { ExpectedObject = snapshots[i].Object };
        return zones.MoveCardsReportingAsync(moves, ctx);
    }

    private static ZoneMove SacrificeMove(ICard card, SacrificeCause cause) =>
        new(card, ZoneType.Graveyard) { Sacrificed = true, SacrificeCause = cause };

    // CR 704.5: the isolated rule harness has no game zone service to move through.
    internal static void PutDetachedInGraveyard(ICard card) => card.SetZone(ZoneType.Graveyard);

    internal void Discard(ICard card, Player player) =>
        ApplyMove(new ZoneMove(card, ZoneType.Graveyard, player), ZoneType.Hand, discarded: true);

    private void ApplyMove(ZoneMove move, ZoneType fromZone, Zone? libraryCastStack = null, bool discarded = false)
    {
        var intent = IntentFor(move, fromZone, completingLibraryCast: libraryCastStack is not null);
        if (intent is null) return;
        if (discarded) intent = DiscardCastMove.WithPermission(intent);
        if (libraryCastStack is null && TryStageSynchronousMove(intent)) return;
        // An instruction naming even one card may be replaced by several moves (CR 614.6).
        using var eventScope = _simultaneous is null && move.Card.Zone == fromZone && _replacements?.Has<ZoneMoveIntent>() == true
            ? Simultaneously() : null;
        if (_replacements != null)
        {
            var replaced = _replacements.Apply(intent);
            ReleaseReplacedEntry(intent, replaced);
            if (replaced is null) return;
            intent = replaced;
        }

        CommitMove(move.Card, fromZone, intent, requested: move.To,
            direct: libraryCastStack is null ? null : (libraryCastStack, null), expected: move.ExpectedObject);
    }

    /// <summary>
    /// CR 734.1 — put back a card that a reversed action had moved (a cast
    /// that was backed out of or could not be completed). The action is undone,
    /// so the way back is not an event: no replacement effect applies to it
    /// (CR 614.1), whatever replaces a move between those zones (a commander's
    /// owner is not asked, CR 903.9b; "exile it instead" does not exile it).
    /// It is committed and announced like any other move.
    /// </summary>
    internal void PutBackReversed(ICard card, ZoneType fromZone, ZoneType toZone, Player? controller = null)
    {
        card = Revealed(card);
        CommitMove(card, fromZone, BuildIntent(card, fromZone, toZone, controller), isReversal: true);
    }

    /// <summary>
    /// CR 406.3 — exile <paramref name="card"/> face down: only
    /// <paramref name="mayLook"/> may look at it (empty for "you can't look at
    /// it"). Same replacement / event path as <see cref="MoveCard"/>; the flag
    /// is on the card by the time <see cref="CardMovedEvent"/> is published.
    /// A replacement that sends the card elsewhere leaves it face up there.
    /// </summary>
    public void ExileFaceDown(ICard card, ZoneType fromZone, IReadOnlyCollection<Player> mayLook, Player? controller = null)
    {
        ArgumentNullException.ThrowIfNull(mayLook);
        card = Revealed(card);
        if (!CanProposeMove(card, fromZone, ZoneType.Exile, controller)) return;
        var intent = BuildIntent(card, fromZone, ZoneType.Exile, controller);
        if (TryStageSynchronousMove(intent, mayLook)) return;
        if (_replacements != null)
        {
            var replaced = _replacements.Apply(intent);
            if (replaced is null) return;
            intent = replaced;
        }

        CommitMove(card, fromZone, intent, faceDownLookers: mayLook, requested: ZoneType.Exile);
    }

    /// <summary>
    /// PLAN 08 — async twin of <see cref="MoveCard"/>. Pushes the would-move
    /// through <see cref="ReplacementBus.ApplyAsync{TIntent}"/> with the live
    /// <paramref name="ctx"/> so prompting battlefield-entry replacements
    /// (shock-land "pay 2 life", Mox Diamond "discard a land") genuinely
    /// <c>await</c> the controller's agent rather than blocking a thread-pool
    /// thread. Non-prompting replacements behave identically to the sync path.
    /// </summary>
    public ValueTask MoveCardAsync(
        ICard card, ZoneType fromZone, ZoneType toZone, ResolutionContext ctx,
        Player? controller = null, bool entersTapped = false, (CounterType Type, int Amount)? entersWith = null, AuraEntry? auraEntry = null, bool entersFlipped = false) =>
        MoveCardAsync(card, fromZone, toZone, ctx, controller, entersTapped, entersWith, auraEntry, entersFlipped, castX: null);

    internal ValueTask MoveWithCommittedEntryAsync(Permanent card, ZoneType fromZone, ObjectRef origin, ResolutionContext ctx,
        Player controller, bool tapped, Action<Permanent, ObjectRef>? onSettledEntry) =>
        MoveCardAsync(card, fromZone, ZoneType.Battlefield, ctx, controller, tapped, entersWith: null,
            auraEntry: null, entersFlipped: false, castX: null, origin: origin, onSettledEntry: onSettledEntry);

    internal ValueTask MoveResolvedSpellAsync(Spells.ISpell spell, ZoneType destination, ResolutionContext ctx,
        AuraEntry? attachment, bool tapped = false, Action<Permanent, ObjectRef>? onSettledEntry = null) =>
        MoveCardAsync(spell.Card, spell.Card.Zone, destination, ctx,
            destination == ZoneType.Battlefield ? spell.Controller : null, tapped, null, attachment, false,
            destination == ZoneType.Battlefield ? spell.ChosenX : null,
            destination == ZoneType.Battlefield ? SpellColorState.OnEntry(spell, Spells.PaidCostsOnEntry.Of(spell, ctx)) : null,
            onSettledEntry: onSettledEntry,
            pricePaid: destination == ZoneType.Battlefield ? Spells.PaidCostsOnEntry.PriceOf(spell) : null);

    // CR 608.2n, 616.1. Offer the ordinary graveyard move to all replacements.
    internal async ValueTask MoveSpellWithReplacementsAsync(Spells.Spell spell, ResolutionContext ctx)
    {
        RequireReportableMove();
        var card = Revealed(spell.Card);
        var physical = (Card)MoveIdentity(card);
        if (physical.HeldBy?.Type != ZoneType.Stack) return;
        var original = physical.Ref;
        var transforms = physical.MdfcState?.TransformCount;
        if (IntentFor(new ZoneMove(card, ZoneType.Graveyard), ZoneType.Stack) is not { } initial) return;
        var intent = new Spells.SpellResolutionMove(initial, spell);
        var moves = await CommitReportingAsync([new(intent)], ctx).ConfigureAwait(false);

        if (moves is [{ From: ZoneType.Stack, To: ZoneType.Exile, Original: var departed, Rebounded: true, Result: { } exiled }]
            && departed == original)
            Keywords.Rebound.Register(spell.Controller, physical, original, transforms, exiled);
    }

    private ValueTask MoveCardAsync(
        ICard card, ZoneType fromZone, ZoneType toZone, ResolutionContext ctx,
        Player? controller, bool entersTapped, (CounterType Type, int Amount)? entersWith, AuraEntry? auraEntry, bool entersFlipped,
        int? castX, Action<Permanent, ObjectRef>? onCommittedEntry = null, ObjectRef? origin = null,
        Action<Permanent, ObjectRef>? onSettledEntry = null, PutWithAbility? putWith = null,
        AlternativePriceKeyword? pricePaid = null)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        card = Revealed(card);
        var intent = IntentFor(new ZoneMove(card, toZone, controller, entersTapped)
        {
            EntersWith = entersWith,
            AuraEntry = auraEntry,
            EntersFlipped = entersFlipped,
            CastX = castX,
            PutWith = putWith,
        }, fromZone);
        if (pricePaid is not null && intent is not null) intent = intent with { PricePaidOnEntry = pricePaid };
        return intent is null ? ValueTask.CompletedTask : MoveTogetherAsync(
            [new(intent) { OnCommittedEntry = onCommittedEntry, OnSettledEntry = onSettledEntry }], ctx, singleOrigin: origin);
    }

    private ZoneMoveIntent? IntentFor(ZoneMove move, ZoneType from, bool completingLibraryCast = false)
    {
        if (!CanProposeMove(move.Card, from, move.To, move.Controller, completingLibraryCast)) return null;
        var intent = BuildIntent(move.Card, from, move.To, move.Controller) with
        {
            EntersTapped = move.EntersTapped,
            EntersFlipped = move.EntersFlipped,
            AuraEntry = move.AuraEntry,
            Sacrificed = move.Sacrificed,
            SacrificeCause = move.SacrificeCause,
            CastX = move.CastX,
            PutWith = move.PutWith,
        };
        return move.EntersWith is { } counters ? intent.WithExtraCounter(counters.Type, counters.Amount) : intent;
    }

    private bool CanProposeMove(ICard card, ZoneType from, ZoneType to, Player? controller, bool completingLibraryCast = false) =>
        (completingLibraryCast || !IsLiftedLibraryCast(card))
        && (!AlreadyMovingTogether(card) || CanEnlistMove(card))
        && !IsTokenThatLeft(card, from) && !RefusedForALeaver(card, to, controller)
        && (to != ZoneType.Battlefield || !CannotBeOnTheBattlefield(card));

    // CR 304.4, 307.4, 712.11b. An instant or sorcery card, a modal double-faced card with such a front face included,
    // stays where it is. A face-down entry is a creature whatever the card is (CR 708.2a).
    private static bool CannotBeOnTheBattlefield(ICard card) =>
        card is not ManifestedCreature
        && (CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery));

    private bool TryStageSynchronousMove(ZoneMoveIntent intent, IReadOnlyCollection<Player>? faceDownLookers = null,
        (Zone Zone, int? Index)? direct = null)
    {
        if (_simultaneous is not { Batch: not null } preparing) return false;
        preparing.Include([new(intent, direct)], preparing.Context!, null, synchronous: true, faceDownLookers: faceDownLookers);
        return true;
    }

    private ICard? _askingForEntry;

    private void StageSynchronousContribution(Preparation input, SimultaneousScope together, EntryBatch batch)
    {
        if (PrepareSynchronousContribution(input, batch) is { } ready)
            together.AddPrepared(ready, input);
        else
            batch.DropPayments(input.Position);
    }

    private PreparedMove? PrepareSynchronousContribution(Preparation input, EntryBatch batch)
    {
        var (original, direct, onEntered) = input.Move;
        var intent = _replacements is null ? original : _replacements.ApplyDuringEntry(original, batch,
            direct.HasValue ? NoteDirectChoiceSkipped(original.Card) : null);
        ReleaseReplacedEntry(original, intent);
        if (intent is null) return null;
        var card = original.Card;
        if (!input.IsCurrent || RefusedForALeaver(card, intent.ToZone, intent.Controller))
        {
            ReleaseReplacedEntry(original, null);
            return null;
        }
        if (intent.ToZone == original.FromZone && intent.ToZone != original.ToZone)
        {
            RestoreSameZone(card, original.FromZone);
            return null;
        }
        intent = EntryCounters.Resolve(BattleProtection.BeforeEntry(intent), _replacements);
        return Prepare(new(card, original.FromZone, intent, batch.FaceDownLookers, direct, onEntered, null, input.Stamp));
    }

    private async ValueTask<PreparedMove?> PrepareMoveAsync(PlannedMove planned, ResolutionContext ctx, ObjectRef? expected)
    {
        var (original, direct, onEntered) = planned;
        var card = original.Card;
        var previous = _askingForEntry;
        if (original.ToZone == ZoneType.Battlefield)
        {
            _askingForEntry = card;
            ctx = ctx with { EntryTarget = card };
        }
        try
        {
            var intent = _replacements is null || planned.StateCheckMove is not null && !_replacements.Has<ZoneMoveIntent>() ? original
                : await _replacements.ApplyAsync(original, ctx).ConfigureAwait(false);
            ReleaseReplacedEntry(original, intent);
            if (intent is null) return null;
            if (intent.ToZone == original.FromZone && intent.ToZone != original.ToZone)
            {
                RestoreSameZone(card, original.FromZone);
                return null;
            }
            // CR 310.12a, 614.12: the protector is chosen once the replacements have settled what
            // enters, and before its counters are resolved.
            intent = await BattleProtection.BeforeEntryAsync(intent, ctx).ConfigureAwait(false);
            // #4425 — CR 616.1: the entering permanent's controller orders the counter-placement
            // replacements for its entry counters (CR 122.6).
            intent = await EntryCounters.ResolveAsync(intent, _replacements, ctx).ConfigureAwait(false);
            ctx.Ct.ThrowIfCancellationRequested();
            if (!IsCurrentMove(card, original.FromZone, expected) || RefusedForALeaver(card, intent.ToZone, intent.Controller))
            {
                ReleaseReplacedEntry(original, null);
                return null;
            }
            var move = new PendingMove(card, original.FromZone, intent, ctx.EntryBatch?.FaceDownLookers, direct, onEntered, null, expected)
            {
                OnCommittedEntry = planned.OnCommittedEntry,
                OnSettledEntry = planned.OnSettledEntry,
                EntryAllowed = planned.EntryAllowed,
            };
            var ready = await PrepareAsync(move, ctx).ConfigureAwait(false);
            ctx.Ct.ThrowIfCancellationRequested();
            if (move.IsCurrent && !RefusedForALeaver(card, intent.ToZone, intent.Controller)) return ready;
            ReleaseReplacedEntry(original, null);
            return null;
        }
        catch (EntryBoardChanged) when (original.ToZone == ZoneType.Battlefield && card is Permanent entrant)
        {
            // The same token may enter on the next preparation. Its creation text
            // survives while mutable as-enters choices are made again (CR 111.3).
            CopyGifts.AbandonEntry(entrant, keepTokenBuild: true);
            throw;
        }
        catch
        {
            ReleaseReplacedEntry(original, null);
            throw;
        }
        finally
        {
            _askingForEntry = previous;
        }
    }

    /// <summary>CR 111.8 — a token that has left the battlefield can't move to
    /// another zone or come back: it stays where it is until state-based
    /// actions remove it (CR 704.5d). A new token comes from no zone, and a
    /// token spell from the stack.</summary>
    private static bool IsTokenThatLeft(ICard card, ZoneType fromZone) =>
        card is Permanent { IsToken: true }
        && fromZone is ZoneType.Graveyard or ZoneType.Exile or ZoneType.Hand or ZoneType.Library;

    /// <summary>
    /// CR 614 — validate the transition and build the would-move
    /// <see cref="ZoneMoveIntent"/> that gets pushed through the replacement
    /// bus. Shared by the sync (<see cref="MoveCard"/>) and async
    /// (<see cref="MoveCardAsync"/>) entry points.
    /// CR 113.5 — mirror the live <see cref="Card.WasCast"/> stamp onto the
    /// intent so battlefield-entry replacements (Containment Priest's "if it
    /// wasn't cast, exile it instead") can read the cast posture off the
    /// in-flight intent without re-fetching the card. SpellCastFlow sets
    /// Card.WasCast at stack push time, so the Stack → Battlefield move
    /// propagates true; non-cast paths (reanimation, Sneak Attack, Show and
    /// Tell, blink, token ETB, Aether Vial) leave Card.WasCast = false and
    /// the intent mirrors that.
    /// </summary>
    private ZoneMoveIntent BuildIntent(ICard card, ZoneType fromZone, ZoneType toZone, Player? controller)
    {
        if (card == null) throw new ArgumentNullException(nameof(card));

        if (card.Zone != fromZone)
        {
            throw new InvalidZoneTransitionException(
                fromZone, toZone,
                $"Card is not in expected zone. Expected: {fromZone}, Actual: {card.Zone}");
        }

        if (!IsValidZoneTransition(fromZone, toZone))
        {
            throw new InvalidZoneTransitionException(fromZone, toZone);
        }

        var wasCast = (card as Card)?.WasCast ?? false;
        return new ZoneMoveIntent(card, fromZone, toZone, controller, WasCast: wasCast);
    }

    /// <summary>
    /// Apply the post-replacement <paramref name="intent"/> to game state —
    /// the destination zone move, controller stamp, ETB tap / counter
    /// bookkeeping, <see cref="CardMovedEvent"/> publish, and CR 400.7 cast-
    /// sentinel lifecycle. Shared tail of <see cref="MoveCard"/> /
    /// <see cref="MoveCardAsync"/>; identical behaviour regardless of which
    /// bus path produced the intent.
    /// </summary>
    /// <summary>The card <paramref name="card"/> stands in for: the card a
    /// face-down permanent represents (CR 708.9) or the double-faced card a
    /// back-face object is a face of (CR 712.6a). Null for every other
    /// card.</summary>
    internal static Card? StandsFor(ICard card) => card switch
    {
        ManifestedCreature faceDown => faceDown.UnderlyingCard as Card,
        Card c => c.BackFaceOf,
        _ => null,
    };

    /// <summary>CR 708.9 / 712.6a — a face-down permanent or back-face object
    /// that already left the stack or battlefield is the card it stood for: a
    /// later move of that object (an effect acting on the leaves/dies event's
    /// card) moves that card.</summary>
    private static ICard Revealed(ICard card) =>
        StandsFor(card) is { } real
            && card is Card { HeldBy: null, Zone: not (ZoneType.Battlefield or ZoneType.Stack) } gone
            && real.Zone == gone.Zone
            ? real
            : card;

    /// <summary>
    /// CR 712.3 / 601.2a — a back-face cast or land play begins: the object
    /// built for the face takes the double-faced card's place, in the same zone
    /// at the same position. Not a zone change for either: the card is set
    /// aside until the face object leaves the stack or battlefield (CR 712.6a,
    /// the move then moves the card) or the attempt is reversed
    /// (<see cref="RemoveStandInFace"/>). A card held by no zone list (a unit
    /// test's) leaves the face object in its owner's hand.
    /// </summary>
    internal static void StandInFace(Card card, Card face)
    {
        face.BackFaceOf = card;
        face.PrintedDefinition = card.PrintedDefinition;
        face.ContinueIncarnation(card);
        card.Owner?.Game?.ReplayInstances.Share(card, face);
        var zone = card.HeldBy as Zone ?? (Zone)(card.Owner ?? face.Owner)!.Zones.Hand;
        var index = zone.CardsView.TakeWhile(c => !ReferenceEquals(c, card)).Count();
        card.SetAside();
        face.BeginCommit();
        try
        {
            zone.Place(face, index);
        }
        finally
        {
            face.EndCommit();
        }
        face.TakePermissionsOf(card);
    }

    /// <summary>CR 734.1 — undo <see cref="StandInFace"/> for a face object
    /// that is still where it was put: the card is back in
    /// <paramref name="zone"/> at <paramref name="index"/>, and the face object
    /// is nowhere.</summary>
    internal static void RemoveStandInFace(Card face, Zone zone, int index)
    {
        var card = face.BackFaceOf!;
        face.SetAside();
        card.ReturnFromAside(zone, index);
    }

    /// <summary>CR 603.10a, 613 — the types and subtypes a permanent has on the
    /// battlefield right now, layers included (an animated Mutavault is a
    /// creature). Read before the move; other cards: their own lists.</summary>
    private static (List<CardType>? Types, List<CardSubtype>? Subtypes) LkiCharacteristics(ICard card)
    {
        if (card is Permanent { ActiveEffects: { } fx } perm)
        {
            var chars = fx.Compute(perm);
            return (chars.Types.ToList(), chars.Subtypes.ToList());
        }
        return (CurrentCharacteristics.Types(card).ToList(), CurrentCharacteristics.Subtypes(card).ToList());
    }

    /// <summary>
    /// CR 708.9 / 712.6a / 400.7 — a face-down permanent leaving the
    /// battlefield, or a back-face object leaving for a zone other than the
    /// stack or battlefield, is the card it stood for in its new zone, face up:
    /// the stand-in is removed (it exists nowhere afterwards) and the card is
    /// put into the destination. The move event names the object that left
    /// (LKI for leaves/dies triggers, CR 603.10) with
    /// <see cref="CardMovedEvent.RevealedCard"/> = the card.
    /// </summary>
    private Announcement CommitStandInLeave(Card standIn, Card card, ZoneType fromZone, ZoneMoveIntent intent,
        (Zone Zone, int? Index)? direct, CommitScope commit, Announcement announcement, bool deferNotification)
    {
        var to = intent.ToZone;
        var owner = card.Owner ?? standIn.Owner;

        (standIn as ManifestedCreature)?.ClearFaceDownState();   // revealed on departure
        if (standIn.BackFaceOf is not null) card.ContinueIncarnation(standIn);
        standIn.ChangeZone(to, null, deferNotification, stackPower: announcement.StackPower); // leaves in no zone list
        standIn.HeldBy?.RemoveCard(standIn);
        standIn.Owner?.Zones.GetZone(fromZone).RemoveCard(standIn);
        if (!ReferenceEquals(standIn.Controller, standIn.Owner))
            standIn.Controller?.Zones.GetZone(fromZone).RemoveCard(standIn);

        card.SetController(owner);
        card.ChangeZone(to, null, deferNotification);
        if (direct is { } d && d.Zone.Type == to) d.Zone.Place(card, d.Index);
        else (owner?.Zones.GetZone(to) as Zone)?.Place(card, index: null);

        var result = card.Ref;
        intent.CompleteExile(card);
        commit.End();
        announcement.Moved.Arrival = card.Owner?.Game?.ObserveCard?.Invoke(card, to);
        announcement.Moved.CompleteDeparture();
        return announcement with { Result = result };
    }

    /// <summary>
    /// CR 701.40a / 701.58a / 708.2 — the card a face-down permanent
    /// represents (manifest, manifest dread, cloak) has left its zone and is
    /// under that permanent: in no zone list, its zone reading
    /// <see cref="ZoneType.Exile"/> as the sentinel the face-down leave
    /// (<see cref="CommitStandInLeave"/>, CR 708.9) and <see cref="Revealed"/>
    /// read. One zone change, not announced: the face-down permanent's own
    /// entry is the move the game sees (#3929: a caller's bare set of a
    /// funnelled zone is not a zone change, so this must be a commit).
    /// </summary>
    private static void StashUnderFaceDown(Card card, bool deferNotification)
    {
        card.HeldBy?.RemoveCard(card);
        card.ChangeZone(ZoneType.Exile, null, deferNotification);
    }

    /// <summary>
    /// CR 103.5 — a mulligan puts cards from a player's opening hand into
    /// their library (shuffled back, or the London mulligan's bottom cards)
    /// while the game is being started, before any turn: on the bottom, as
    /// the list's end. One zone change (CR 400.7), made here as a commit and
    /// not announced, as the opening-hand draw it undoes is not: nothing can
    /// see it yet, and the player's own deck is not a move a client shows.
    /// </summary>
    internal static void PutIntoLibraryForMulligan(Card card, Player player)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(player);
        card.BeginCommit();
        try
        {
            card.HeldBy?.RemoveCard(card);
            ((Zone)player.Zones.Library).Place(card, index: null);
        }
        finally
        {
            card.EndCommit();
        }
    }

    /// <summary>
    /// #4510 — put <paramref name="card"/> into <paramref name="destination"/>
    /// as a starting position (<see cref="Majik.Core.Game.Game.Place"/>): the
    /// commit of a move without the move. Nothing replaces it and nothing is
    /// announced. The card arrives as <see cref="CommitMove"/> makes it arrive
    /// (controller, the zone's own placement with its battlefield registrations
    /// and layers, timestamp), with what an entry on an earlier turn would have
    /// left: its printed loyalty and no summoning sickness.
    /// </summary>
    internal void CommitStartingPosition(Card card, Zone destination)
    {
        // A starting position can transfer a permanent already in play.
        // Include removal and controller assignment in the placement checkpoint.
        using var placement = card.Zone == ZoneType.Battlefield || destination.Type == ZoneType.Battlefield
            ? Primitives.Fx.ChangeTogether(destination.Player) : null;
        var commit = new CommitScope(card);
        try
        {
            card.HeldBy?.RemoveCard(card);
            var madeThere = card.Zone == destination.Type;
            var setup = new ZoneMoveIntent(card, ZoneType.Library, destination.Type, destination.Player);
            var protector = BattleProtection.BeforeEntry(setup).BattleProtectorId;
            // Controller first, so what it registers as it arrives reads it.
            TakeController(card, destination.Type, destination.Player);
            destination.Place(card, index: null);
            // CR 613.7d: stamped by the zone change itself (Card.Zone), except a
            // card placed in the zone it was made in (a library), which changes none.
            if (madeThere) card.StampAsSetUp(Majik.Core.Game.TimestampAuthority.For(card));
            if (destination.Type == ZoneType.Battlefield && card is Permanent permanent)
            {
                permanent.BattleProtectorId ??= protector;
                EntryCounters.PlaceOnSetUpBoard(permanent); // CR 306.5b, 310.4b
                permanent.ClearSummoningSickness();         // CR 302.6
            }
        }
        finally
        {
            commit.End();
        }
    }

    /// <summary>
    /// CR 800.4a — <paramref name="objects"/> leave the game, all at once: each
    /// is taken out of the zone list that holds it and is in no zone from then
    /// on. For each it is one zone change (CR 400.7), so the object ends and
    /// everything that tracks it (an effect, a delayed trigger, an attachment:
    /// <see cref="TrackedObject"/>) stops applying. Nothing replaces it: it is
    /// not a move to another zone (CR 614 has nothing to act on), and a
    /// commander does not go to the command zone (CR 903.9 names the zones).
    /// <para>CR 603.6c — a permanent that leaves the game this way has left the
    /// battlefield: once all of them are gone, each one's leave is announced
    /// with its last known information, so leaves-the-battlefield abilities of
    /// the players still in the game trigger and an "until this leaves the
    /// battlefield" duration ends. Face-down spells also have an announcement
    /// for their required reveal (CR 708.9).</para>
    /// Called only by the one procedure for leaving the game
    /// (<see cref="Majik.Core.Game.Game.Leave(Player, Majik.Core.Game.LeaveReason)"/>).
    /// </summary>
    internal void RemoveFromGame(IReadOnlyList<Card> objects, IReadOnlyList<Majik.Core.Stack.CastInProgress> proposals,
        Action removeOtherOwnedObjects)
    {
        var announcements = new List<Announcement>();
        List<Primitives.DepartureHold>? silentReturns = null;
        List<CardRevealedEvent>? phasedReveals = null;
        foreach (var card in objects)
        {
            if (card.HasLeftTheGame) continue;
            // CR 702.26k, 610.3. The owner takes the phased-out object without a
            // zone-change trigger. Its actual departure still ends linked exile.
            if (card is Permanent { IsPhasedOut: true })
            {
                if (card.ExistingPermanentState!.ReturnsOnDeparture is { } release)
                    (silentReturns ??= []).AddRange(release);
                // CR 708.9: the owner still reveals a face-down permanent on leaving.
                if (FaceDownRevealEvent(card, "PlayerLeft") is { } reveal)
                    (phasedReveals ??= []).Add(reveal);
                continue;
            }
            if (card.Zone == ZoneType.Battlefield
                // CR 734.1 — a proposal that the leaving player cannot
                // complete is undone. It was never a spell to reveal.
                || card is Permanent { Zone: ZoneType.Stack, IsFaceDown: true }
                    && !proposals.Any(p => ReferenceEquals(p.Card, card)))
                announcements.Add(Occurrence(card, card.Zone, ZoneType.None));
        }
        MatchDepartures(announcements);
        using (Triggers?.Layers?.ChangeTogether())
        {
            CommitDepartures(objects, announcements);
            removeOtherOwnedObjects();
        }

        // CR 610.3d. Collect the announced returns with the silent ones so the
        // entire departure owes a single return batch.
        if (silentReturns is not null)
            foreach (var announcement in announcements)
                if (TriggerManager.TakeDepartureHolds(announcement.Moved) is { } release)
                    silentReturns.AddRange(release);

        AnnounceTogether(announcements);
        if (phasedReveals is not null)
            foreach (var reveal in phasedReveals) _eventBus?.Publish(reveal);
        if (silentReturns is not null) Triggers?.QueueReturns(silentReturns);
    }

    private static void CommitDepartures(IReadOnlyList<Card> objects, List<Announcement> announcements)
    {
        Dictionary<Card, Card.StackPowerSnapshot>? spellPower = null;
        foreach (var card in objects)
            if (!card.HasLeftTheGame && card.Zone == ZoneType.Stack && card.CaptureStackPower() is { } power)
                (spellPower ??= new(ReferenceEqualityComparer.Instance)).Add(card, power);

        foreach (var card in objects)
        {
            if (card.HasLeftTheGame) continue;
            var commit = new CommitScope(card);
            try
            {
                card.LeaveTheGame(spellPower?.TryGetValue(card, out var power) == true ? power : null);
                // The card a face-down permanent or a back face stood for
                // (CR 708.9, 712.6a) is set aside in no list: it goes with it.
                if (StandsFor(card) is { HasLeftTheGame: false } stoodFor) stoodFor.LeaveTheGame();
            }
            finally
            {
                commit.End();
            }
        }
        foreach (var announcement in announcements) announcement.Moved.CompleteDeparture();
    }

    /// <summary>CR 800.4b / 800.4d — a move that cannot happen because of a
    /// player who has left the game: <paramref name="card"/> has left it with
    /// its owner, or it would be put onto the battlefield under the control of
    /// a player who has left (it stays in the zone it is in; a token is not
    /// created).</summary>
    private static bool RefusedForALeaver(ICard card, ZoneType toZone, Player? controller) =>
        card is Card { HasLeftTheGame: true }
        || (toZone == ZoneType.Battlefield && (controller ?? card.Owner) is { HasLost: true });

    /// <summary>CR 110.2 / 108.4a — the controller of a card arriving in a
    /// zone: <paramref name="entering"/> on the battlefield, its owner in a
    /// zone where cards have no controller.</summary>
    private static void TakeController(ICard card, ZoneType zone, Player? entering)
    {
        if (zone == ZoneType.Battlefield)
        {
            if (entering != null) card.SetController(entering);
        }
        else if (zone is ZoneType.Hand or ZoneType.Library
                 or ZoneType.Graveyard or ZoneType.Exile
                 or ZoneType.Sideboard or ZoneType.Command)
        {
            card.SetController(card.Owner);
        }
    }

    /// <summary>
    /// #3882 / #3888 / #3929 / #3933 — a card a caller is adding directly to
    /// <paramref name="destination"/> (a player's graveyard, exile,
    /// battlefield or library, at <paramref name="index"/>; see <see cref="Zone"/>), usually after taking it out of
    /// <paramref name="fromZone"/> itself. The same move as
    /// <see cref="MoveCard"/>: replacements are applied (CR 614), the zone
    /// changes once (CR 400.7) and the move is announced once with its
    /// last-known controller (CR 603.6a, 603.10a). A card put onto a
    /// battlefield enters under that battlefield's player's control (CR 110.2)
    /// and gets its enters-the-battlefield replacements here (enters tapped,
    /// enters with counters, CR 614.1c-d). When a replacement sends it
    /// elsewhere it goes to the replacement destination. A refused battlefield entry
    /// leaves the card at its original position (Rule 303.4g).
    /// <para>
    /// The caller's effect is synchronous, so a replacement that needs a
    /// player's choice (a shock land's "you may pay 2 life", "you may have it
    /// enter as a copy", "as it enters, choose") cannot ask here: it is not
    /// applied, as before this funnel existed, and
    /// <see cref="ChoiceReplacementSkipped"/> reports it. Such sites move
    /// through <see cref="MoveCardAsync"/> instead.
    /// </para>
    /// </summary>
    internal void CommitDirectMove(Card card, ZoneType fromZone, Zone destination, int? index)
    {
        if (AlreadyMovingTogether(card) && (destination.Type != ZoneType.Battlefield || !CanEnlistMove(card)))
        {
            RestoreSameZone(card, fromZone);
            return;
        }
        var controller = destination.Type == ZoneType.Battlefield ? destination.Player : null;
        // Restore a caller's provisional removal before replacements or simultaneous
        // choices inspect the old game. The commit removes it if entry succeeds.
        if (destination.Type == ZoneType.Battlefield && card.HeldBy is null
            && card.RemovedFrom is { } removed && removed.Zone.Type == fromZone)
            removed.Zone.Place(card, removed.Index);
        if (RefusedForALeaver(card, destination.Type, controller))
        {
            // CR 800.4b — it stays in the zone it is in. The caller has
            // usually taken it out of that zone's list already: put it back.
            if (!card.HasLeftTheGame && card.HeldBy is null
                && card.Owner?.Zones.GetZone(fromZone) is Zone source && fromZone != ZoneType.None)
            {
                card.BeginCommit();
                try { source.Place(card, index: null); }
                finally { card.EndCommit(); }
            }
            return;
        }
        var intent = new ZoneMoveIntent(card, fromZone, destination.Type, controller, WasCast: card.WasCast);
        // CR 614.6, 616.1. Competing contributions are ordered before they spend
        // replacements. A battlefield add keeps its explicit destination and index.
        if (destination.Type == ZoneType.Battlefield && TryStageSynchronousMove(intent, direct: (destination, index)))
            return;
        if (_replacements != null)
        {
            var replaced = _replacements.ApplyWithoutChoices(intent, NoteDirectChoiceSkipped(card));
            ReleaseReplacedEntry(intent, replaced);
            if (replaced is null && destination.Type == ZoneType.Battlefield) return;
            intent = replaced ?? intent;
        }

        CommitMove(card, fromZone, intent, direct: (destination, index));
    }

    private Action<object> NoteDirectChoiceSkipped(ICard card) =>
        skipped => ChoiceReplacementSkipped?.Invoke(card, skipped);

    /// <summary>
    /// #3933 — put a new object onto <paramref name="controller"/>'s
    /// battlefield: a token being created (CR 111.1-2), a copy made as a token,
    /// or the face-down permanent that stands for a manifested card (CR
    /// 701.40a, from its library). The object is in no zone yet: it starts in
    /// <paramref name="from"/> (<see cref="ZoneType.None"/> for a token, which
    /// comes from no zone and is not a card, CR 111.6; it never passes through
    /// a library). The move is the same as <see cref="MoveCard"/>:
    /// replacements are applied (CR 614: enters tapped, enters with counters),
    /// it enters under <paramref name="controller"/>'s control (CR 110.2) and
    /// is announced once. A replacement that cancels the move leaves the
    /// object in no list: it was not put onto the battlefield.
    /// <paramref name="entersTapped"/> is "create a tapped token": the status
    /// it enters with (CR 110.5b), not a tap.
    /// </summary>
    public void PutNewObjectOntoBattlefield(
        Card obj, Player controller, ZoneType from = ZoneType.None, bool entersTapped = false, int plusOneCounters = 0,
        AuraEntry? auraEntry = null, Action<Permanent>? onEntered = null)
    {
        if (NewObjectEntry(obj, controller, from, entersTapped, plusOneCounters, auraEntry) is { } intent)
            PlaceNewObject(intent, controller, onEntered);
    }

    // CR 614.6. A synchronous replacement can enlist new entries in the event being replaced.
    internal void ContributeNewObjects(IReadOnlyList<NewEntry> entries)
    {
        foreach (var (obj, controller) in entries)
            ContributeNewObject(obj, controller, false, 0, null);
    }

    internal void ContributeNewObject(Card obj, Player controller, bool entersTapped, int plusOneCounters,
        Action<Permanent>? onEntered)
    {
        if (_simultaneous is null)
            throw new InvalidOperationException("New objects must join an open move event.");
        if (NewObjectEntry(obj, controller, ZoneType.None, entersTapped, plusOneCounters, null) is { } intent)
            PlaceNewObject(intent, controller, onEntered);
    }

    private void PlaceNewObject(ZoneMoveIntent intent, Player controller, Action<Permanent>? onEntered)
    {
        var direct = ((Zone)controller.Zones.Battlefield, (int?)null);
        if (_simultaneous is { Batch: not null } preparing)
        {
            preparing.Include([new(intent, direct, onEntered)], preparing.Context!, null);
            return;
        }
        var card = intent.Card;
        var from = intent.FromZone;
        var physical = MoveIdentity(card) as Card;
        var faceDownEntry = physical is not null && !ReferenceEquals(physical, card);
        using var scope = faceDownEntry ? Simultaneously() : null;
        var holding = faceDownEntry ? _simultaneous : null;
        var expected = faceDownEntry ? physical!.Ref : (ObjectRef?)null;
        if (faceDownEntry && !IsCurrentMove(card, from, expected)) return;
        var original = intent;
        holding?.ReservePhysical(physical!, original, expected!.Value);
        try
        {
            if (_replacements != null)
            {
                var replaced = _replacements.Apply(intent);
                ReleaseReplacedEntry(intent, replaced);
                if (replaced is null) return;
                intent = replaced;
            }
            CommitMove(card, from, intent, direct: direct, onEntered: onEntered, requested: ZoneType.Battlefield,
                expected: expected);
        }
        finally
        {
            if (holding is not null && !holding.Holds(physical!)) holding.ReleaseReservation(physical!, original);
        }
    }

    internal ValueTask PutNewObjectOntoBattlefieldAsync(Card obj, Player controller, ResolutionContext ctx,
        ZoneType from, bool entersTapped, AuraEntry? auraEntry, Action<Permanent> onEntered, int? castX = null,
        Action<Permanent, ObjectRef>? onCommittedEntry = null,
        Action<Permanent, ObjectRef>? onSettledEntry = null, AlternativePriceKeyword? pricePaid = null) =>
        NewObjectEntry(obj, controller, from, entersTapped, 0, auraEntry) is { } intent
            ? MoveTogetherAsync([new(intent with { CastX = castX, PricePaidOnEntry = pricePaid }, ((Zone)controller.Zones.Battlefield, null), onEntered)
                { OnCommittedEntry = onCommittedEntry, OnSettledEntry = onSettledEntry }], ctx)
            : ValueTask.CompletedTask;

    /// <summary>Rule 111.1. New objects created by one instruction enter as one event.</summary>
    internal ValueTask PutNewObjectsOntoBattlefieldAsync(IReadOnlyList<NewEntry> entries, ResolutionContext ctx, bool entersTapped,
        AuraEntry? auraEntry, Action<Permanent>? onEntered = null, Action<Permanent, ObjectRef>? onCommittedEntry = null,
        Action<Permanent, ObjectRef>? onSettledEntry = null,
        Func<IReadOnlyList<NewEntry>, ValueTask>? chooseEntry = null, Predicate<ICard>? entryAllowed = null,
        IReadOnlySet<Card>? tappedEntries = null, int plusOneCountersOnEnter = 0, IReadOnlyList<AuraEntry?>? attachments = null)
    {
        var planned = new List<PlannedMove>(entries.Count);
        for (var i = 0; i < entries.Count; i++)
        {
            var entry = entries[i];
            if (NewObjectEntry(entry.Object, entry.Controller, ZoneType.None,
                    entersTapped || tappedEntries?.Contains(entry.Object) == true,
                    plusOneCountersOnEnter, attachments?[i] ?? auraEntry) is { } intent)
                planned.Add(new(intent, ((Zone)entry.Controller.Zones.Battlefield, null), onEntered)
                {
                    OnCommittedEntry = onCommittedEntry,
                    OnSettledEntry = onSettledEntry,
                    EntryAllowed = entryAllowed,
                });
        }
        return MoveTogetherAsync(planned, ctx, chooseEntry: chooseEntry);
    }

    internal readonly record struct NewEntry(Card Object, Player Controller);

    private ZoneMoveIntent? NewObjectEntry(Card obj, Player controller, ZoneType from, bool entersTapped, int plusOneCounters, AuraEntry? auraEntry)
    {
        ArgumentNullException.ThrowIfNull(obj);
        ArgumentNullException.ThrowIfNull(controller);
        // CR 800.4b — no token is created under the control of a player who
        // has left the game, and no object is put onto the battlefield there.
        if (controller.HasLost)
        {
            if (obj is Permanent refused) CopyGifts.AbandonEntry(refused);
            return null;
        }
        if (AlreadyMovingTogether(obj) && (obj is not ManifestedCreature || !CanEnlistMove(obj))) return null;
        controller.Game?.ReplayInstances.Created(obj);
        obj.StartAsNewObjectIn(from);
        // CR 122.6 — "create a token with N +1/+1 counters on it": the counters it enters with.
        return BuildIntent(obj, from, ZoneType.Battlefield, controller) with
        {
            EntersTapped = entersTapped,
            PlusOneCountersOnEnter = Math.Max(0, plusOneCounters),
            AuraEntry = auraEntry,
        };
    }

    /// <summary>
    /// #3933 — <see cref="PutNewObjectOntoBattlefield(Card, Player, ZoneType)"/>
    /// for a caller that may hold no zone service: with
    /// <paramref name="zones"/> the move is that one; without it the object is
    /// added to the battlefield, which in a live game is the zone service's
    /// direct move. A detached game supplies the same entry rules when the player has no game.
    /// </summary>
    public static void PutNewObjectOntoBattlefield(
        Card obj, Player controller, ZoneService? zones, ZoneType from = ZoneType.None, bool entersTapped = false,
        int plusOneCounters = 0, AuraEntry? auraEntry = null, Action<Permanent>? onEntered = null)
    {
        ArgumentNullException.ThrowIfNull(obj);
        ArgumentNullException.ThrowIfNull(controller);
        // CR 122.6 — counters it enters with are part of the move, which only the zone service makes.
        zones ??= ZoneServiceRegistry.Get(controller);
        if (zones is null && plusOneCounters > 0) throw new InvalidOperationException("An object enters with counters only in a game.");
        (zones ?? Game.GameBuilder.BuildDetached().Services.Zones).PutNewObjectOntoBattlefield(obj, controller, from, entersTapped,
            plusOneCounters, auraEntry, onEntered);
    }

    /// <summary>CR 614.1c / 110.5b — run <paramref name="move"/>, which puts
    /// <paramref name="permanent"/> onto the battlefield, with it entering
    /// tapped. If it does not arrive it keeps no tapped status.</summary>
    internal static void MoveEnteringTapped(Permanent permanent, Action move)
    {
        var set = !permanent.IsTapped;
        if (set) permanent.EnterTapped();
        move();
        if (set && permanent.Zone != ZoneType.Battlefield) permanent.ReverseTap();
    }

    /// <summary>CR 508.4 / 110.5b — the status of a permanent that an effect
    /// puts onto the battlefield tapped, for a caller whose move is already
    /// made. Not a tap: nothing is announced.</summary>
    internal static void GiveEntryTappedStatus(Permanent permanent) => permanent.EnterTapped();

    /// <summary>
    /// CR 110.5b, 614.1c, 603.2e — "put it onto the battlefield tapped" /
    /// "return it tapped": tapped is the status the permanent enters with, so it
    /// is part of the move (replacements and "enters tapped" abilities see it)
    /// and it never becomes tapped. With no zone service (a card built outside
    /// a game) the card is moved between the lists. The card leaves the zone it
    /// is in.
    /// </summary>
    public static void PutOntoBattlefieldTapped(ICard card, Player controller, ZoneService? zones, bool tapped = true)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(controller);
        zones ??= ZoneServiceRegistry.Get(controller);
        if (zones != null)
        {
            zones.MoveCard(card, card.Zone, ZoneType.Battlefield, controller, entersTapped: tapped);
            return;
        }

        if (CannotBeOnTheBattlefield(card)) return;
        // A detached card need not be listed in a source zone. Use the same
        // prepared direct placement as a new object, preserving its actual origin.
        var detached = Game.GameBuilder.BuildDetached().Services.Zones;
        var intent = detached.BuildIntent(card, card.Zone, ZoneType.Battlefield, controller) with { EntersTapped = tapped };
        detached.CommitMove(card, card.Zone, intent, direct: ((Zone)controller.Zones.Battlefield, null));
    }

    /// <summary>
    /// #4710 — an effect puts <paramref name="card"/> onto the battlefield
    /// from the zone it is in, on the awaited move
    /// (<see cref="MoveCardAsync"/>): a choice made as it enters (CR 614.1c
    /// "you may pay 2 life / reveal a card, or it enters tapped", CR 614.12 "as
    /// this enters, choose") is asked through <paramref name="ctx"/>.
    /// <paramref name="zones"/> defaults to <paramref name="controller"/>'s
    /// zone service; with none (a card built outside a game) the card is moved
    /// between the lists, as <see cref="PutOntoBattlefieldTapped"/> does.
    /// <paramref name="tapped"/> is "put onto the battlefield tapped" (CR
    /// 110.5b). Every effect that can put a card with such a choice onto the
    /// battlefield uses this, not the synchronous move (#4801).
    /// </summary>
    public static async ValueTask PutOntoBattlefieldAsync(
        ICard card, Player controller, ResolutionContext ctx, ZoneService? zones = null, bool tapped = false)
    {
        ArgumentNullException.ThrowIfNull(card);
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(ctx);
        zones ??= ZoneServiceRegistry.Get(controller);
        if (zones == null)
        {
            PutOntoBattlefieldTapped(card, controller, zones: null, tapped);
            return;
        }

        await zones.MoveCardAsync(card, card.Zone, ZoneType.Battlefield, ctx, controller, tapped).ConfigureAwait(false);
    }

    /// <summary>CR 614.17. Checks an entry prohibition without applying entry replacements.</summary>
    internal static bool EntryIsProhibited(ICard card, Player controller)
    {
        var zones = ZoneServiceRegistry.Get(controller);
        return zones?._replacements is { } replacements
            && replacements.Prohibits(zones.BuildIntent(card, card.Zone, ZoneType.Battlefield, controller));
    }

    /// <summary>The same for several cards, which enter at the same time (CR 101.4, 613.7m).
    /// Each names its controller.</summary>
    public static ValueTask PutOntoBattlefieldAsync(
        IReadOnlyList<ZoneMove> entries, ResolutionContext ctx, ZoneService? zones = null) =>
        PutOntoBattlefieldAsync(entries, ctx, counters: null, zones);

    internal static ValueTask PutOntoBattlefieldAsync(
        IReadOnlyList<ZoneMove> entries, ResolutionContext ctx, EntryCounters.ConditionalEntryCounters? counters, ZoneService? zones = null)
    {
        ArgumentNullException.ThrowIfNull(entries);
        if (entries.Count == 0) return ValueTask.CompletedTask;
        zones ??= ZoneServiceRegistry.Get(entries[0].Controller) ?? Game.GameBuilder.BuildDetached().Services.Zones;
        return zones.MoveTogetherAsync(zones.Plan(entries, counters), ctx);
    }

    /// <summary>The awaited entry plan with its ordinary counters and replacements, returning the committed object
    /// references and actual destinations (CR 400.7, 614.6, 614.12).</summary>
    internal static ValueTask<IReadOnlyList<CommittedZoneMove>> PutOntoBattlefieldReportingAsync(
        IReadOnlyList<ZoneMove> entries, ResolutionContext ctx, EntryCounters.ConditionalEntryCounters? counters)
    {
        if (entries.Count == 0) return ValueTask.FromResult<IReadOnlyList<CommittedZoneMove>>([]);
        var zones = ZoneServiceRegistry.Get(entries[0].Controller) ?? Game.GameBuilder.BuildDetached().Services.Zones;
        zones.RequireReportableMove();
        return zones.CommitReportingAsync(zones.Plan(entries, counters), ctx);
    }

    /// <summary>Diagnostics (#3929): a replacement that needs a choice met a
    /// direct add and was not applied (see <see cref="CommitDirectMove"/>).</summary>
    internal event Action<ICard, object>? ChoiceReplacementSkipped;

    /// <summary>#4142 — a choice replacement applied on a path that cannot ask
    /// (the synchronous MoveCard) reports that it chose nothing, the same
    /// diagnostic as a direct add that skipped it.</summary>
    internal void ReportChoiceSkipped(ICard card, object replacement)
    {
        ChoiceReplacementSkipped?.Invoke(card, replacement);
        if (ReferenceEquals(card, _askingForEntry) && card.Owner?.Game != null)
            throw new InvalidOperationException($"Awaited entry for {card.Name} skipped a replacement choice.");
    }

    /// <summary>Diagnostics (#3929): a card's zone changed in a live game
    /// without a commit here, so the move was not replaced or announced.
    /// Raised with (card, from, to); <c>LiveTable</c> fails a game on it.</summary>
    internal event Action<ICard, ZoneType, ZoneType>? ZoneChangedOutsideCommit;

    internal void NoteZoneChangeOutsideCommit(ICard card, ZoneType from, ZoneType to) =>
        ZoneChangedOutsideCommit?.Invoke(card, from, to);

    /// <summary>Diagnostics: an announced move of a cost was taken back (CR 734.1), so the
    /// object may make it again. Raised once the object is where it was.</summary>
    internal event Action<ICard>? MoveTakenBack;

    internal void NoteMoveTakenBack(ICard card) => MoveTakenBack?.Invoke(card);

    private void CommitMove(ICard card, ZoneType fromZone, ZoneMoveIntent intent,
        IReadOnlyCollection<Player>? faceDownLookers = null, (Zone Zone, int? Index)? direct = null, Action<Permanent>? onEntered = null,
        Decisions.IDecisions? decisions = null, ZoneType? requested = null, bool isReversal = false, ObjectRef? expected = null)
    {
        if (expected is not null && !IsCurrentMove(card, fromZone, expected))
        {
            ReleaseReplacedEntry(intent, null);
            return;
        }
        if (intent.ToZone == fromZone && (requested ?? direct?.Zone.Type) is { } destination && destination != fromZone)
        {
            RestoreSameZone(card, fromZone);
            return;
        }

        // #4425 — CR 614.12: entry counters are checked against the
        // counter-placement replacements before the permanent is on the
        // battlefield, so its own (Winding Constrictor, Conclave Mentor) do not
        // apply to them. A no-op when MoveCardAsync already resolved them.
        intent = BattleProtection.BeforeEntry(intent);
        intent = EntryCounters.Resolve(intent, _replacements);
        var move = new PendingMove(card, fromZone, intent, faceDownLookers, direct, onEntered, decisions, expected)
            { IsReversal = isReversal };
        if (_simultaneous is { } together && (direct is null || intent.ToZone == ZoneType.Battlefield || direct.Value.Zone.Type == ZoneType.Battlefield))
        {
            together.Add(move);
            return;
        }

        if (Prepare(move) is not { } prepared) return;
        Announcement[] made;
        using (Triggers?.Layers?.ChangeTogether()) made = CommitOne(prepared);
        AnnounceTogether(made);
    }

    private Announcement[] CommitOne(PreparedMove prepared)
    {
        prepared = EnterAsTheCardItself(ResolveFaceDownRedirect(prepared));
        Announcement[] occurrences = [Occurrence(prepared.Move)];
        MatchDepartures(occurrences);
        occurrences[0] = Commit(prepared, occurrences[0]);
        return occurrences;
    }

    // CR 614.6 and 701.40a. Once the proposed face-down entry is redirected,
    // the actual move is the underlying card leaving its original zone.
    private static PreparedMove ResolveFaceDownRedirect(PreparedMove prepared)
    {
        var move = prepared.Move;
        if (move.Intent.ToZone == ZoneType.Battlefield || ManifestingCard(move) is not { } card) return prepared;
        return prepared with { Move = move with { Card = card, Intent = move.Intent with { Card = card } } };
    }

    // CR 701.40a, 708.3, 708.8. The entry was judged as a face-down 2/2 (CR 614.12); what arrives is the creature
    // card itself, face down, so that turning it face up leaves it the same object to everything that names it. A
    // card that is no creature card can't be turned face up, and the stand-in is its permanent.
    private static PreparedMove EnterAsTheCardItself(PreparedMove prepared)
    {
        var move = prepared.Move;
        if (move.Intent.ToZone != ZoneType.Battlefield || ManifestingCard(move) is not Permanent { CanBeItsOwnFaceDownPermanent: true } card) return prepared;
        card.EnterFaceDownAs((ManifestedCreature)move.Card);
        return prepared with { Move = move with { Card = card, Intent = move.Intent with { Card = card } } };
    }

    private static Card? ManifestingCard(PendingMove move) =>
        move.From is not (ZoneType.Battlefield or ZoneType.Stack)
            && move.Card is ManifestedCreature { UnderlyingCard: Card card } && card.Zone == move.From ? card : null;

    private static void RestoreSameZone(ICard card, ZoneType fromZone)
    {
        // CR 400.7, 614.6. A redirect into the source zone leaves the same object there.
        if (card is Card { HeldBy: null, RemovedFrom: { } removed } && removed.Zone.Type == fromZone)
            removed.Zone.Place(card, removed.Index);
    }

    // The protected source must be in its new zone list before a subscriber can act on it.
    private bool NeedsPlacedNotification(PendingMove move) =>
        move.From != move.Intent.ToZone && ActiveFaceDownReservation(move.Card) is not null;

    private void NotifyCommittedMove(PendingMove move, (Card Card, ZoneType From)? revealed = null)
    {
        if (move.Intent.ToZone == ZoneType.Battlefield && move.From is not (ZoneType.Exile or ZoneType.Battlefield or ZoneType.Stack)
            && move.Card is ManifestedCreature { UnderlyingCard: Card underlying }
            && ActiveFaceDownReservation(underlying) is not null)
            underlying.NotifyZoneChange(move.From, ZoneType.Exile);
        if (move.Card is Card card && move.From != move.Intent.ToZone) card.NotifyZoneChange(move.From, move.Intent.ToZone);
        if (revealed is { } underlyingDeparture && underlyingDeparture.From != move.Intent.ToZone)
            underlyingDeparture.Card.NotifyZoneChange(underlyingDeparture.From, move.Intent.ToZone);
        if (move.Intent.ToZone == ZoneType.Battlefield && move.Card is Permanent entrant)
            move.OnEntered?.Invoke(entrant);
    }

    // Only a prepared move can enter or announce. Rule 303.4f/g/i.
    private Announcement Commit(PreparedMove prepared, Announcement occurrence, bool deferNotification = false)
    {
        var move = prepared.Move;
        var underlying = move.Intent.ToZone == ZoneType.Battlefield ? ManifestingCard(move) : null;
        var physical = underlying ?? move.Card as Card;
        var reservation = ActiveFaceDownReservation(move.Card);
        // Entry callbacks may move the new object again. Commit its location and receipt first.
        var recordsEntry = move.Intent.ToZone == ZoneType.Battlefield
            && (move.OnCommittedEntry is not null || move.OnSettledEntry is not null);
        var notifyAfterPlacement = !deferNotification && move.From != move.Intent.ToZone
            && (reservation is not null || recordsEntry);
        (Card, ZoneType)? revealed = notifyAfterPlacement && occurrence.Moved.RevealedCard is Card standInSource
            ? (standInSource, standInSource.Zone) : null;
        var commit = new CommitScope(move.Card);
        try
        {
            if (underlying is not null) StashUnderFaceDown(underlying, reservation is not null);
            var made = CommitMoveCore(move.Card, move.From, move.Intent, move.FaceDownLookers,
                move.Direct, commit, occurrence, prepared.Host?.Current, deferNotification || notifyAfterPlacement,
                move.OnCommittedEntry, move.OnSettledEntry);
            // CR 400.7. Hold the just-placed incarnation through its internal
            // notification. The scope releases it before CardMoved is published.
            if (reservation is { } held && physical is not null) RenewCommittedReservation(physical, held, underlying is not null
                ? ZoneType.Exile : move.Intent.ToZone);
            if (notifyAfterPlacement) NotifyCommittedMove(move, revealed);
            else if (!deferNotification && move.Intent.ToZone == ZoneType.Battlefield && move.Card is Permanent entrant)
                move.OnEntered?.Invoke(entrant);
            return made;
        }
        finally
        {
            commit.End();
        }
    }

    private void RenewCommittedReservation(Card physical, MoveClaim held, ZoneType destination)
    {
        var current = physical.Ref;
        if (physical.Zone != destination || current != new ObjectRef(held.Source.CardId, held.Source.Incarnation + 1)) return;
        _faceDownReservations![physical] = held with { Source = current };
    }

    /// <summary>#3929 — marks the card (and the card it stands in for) as
    /// being moved by this commit, from the start of the move
    /// until just before it is announced: the zone change the commit makes is
    /// the announced one, and the list adds it makes are plain placements.
    /// What the announcement's handlers then do to the card is a new move.</summary>
    private sealed class CommitScope
    {
        private Card? _card;
        private Card? _underlying;

        public CommitScope(ICard card)
        {
            _card = card as Card;
            _underlying = StandsFor(card);
            _card?.BeginCommit();
            _underlying?.BeginCommit();
        }

        public void End()
        {
            _card?.EndCommit();
            _underlying?.EndCommit();
            _card = null;
            _underlying = null;
        }
    }

    private Announcement CommitMoveCore(ICard card, ZoneType fromZone, ZoneMoveIntent intent,
        IReadOnlyCollection<Player>? faceDownLookers, (Zone Zone, int? Index)? direct, CommitScope commit, Announcement occurrence,
        object? enchant, bool deferEntryNotification, Action<Permanent, ObjectRef>? onCommittedEntry,
        Action<Permanent, ObjectRef>? onSettledEntry)
    {
        if (occurrence.Moved.RevealedCard is Card revealed)
            return CommitStandInLeave((Card)card, revealed, fromZone, intent, direct, commit, occurrence, deferEntryNotification);

        var finalToZone = intent.ToZone;
        var finalController = intent.Controller;

        // CR 603.10 — last known information (controller, types, face-down
        // status) was read before any part of the move (CaptureLki): the
        // controller is reset to the owner below (CR 110.2), and inside a
        // simultaneous move the others have not moved yet when it is read.
        // CR 122.6 — the counters it entered with, announced after the move.
        IReadOnlyList<(CounterType Type, int Amount)> entryCounters = [];

        // Rule 709.5d. The door the spell represented enters unlocked, before ETB is observed.
        var enteringDoor = intent.RoomDoorOnEntry;
        if (finalToZone == ZoneType.Battlefield) TakeController(card, finalToZone, finalController ?? card.Owner);
        if (fromZone != ZoneType.Battlefield && finalToZone == ZoneType.Battlefield
            && intent.EnteringFaceOrdinal == 1 && card is Card { MdfcState: { } faces })
            faces.TurnBackFaceUpToEnter();
        if (card is Card moving)
        {
            if (fromZone != ZoneType.Battlefield && finalToZone == ZoneType.Battlefield && intent.EntryAnchorChoice is { } choice)
                moving.ChoicesToWrite.AnchorWord = choice;
            moving.ChangeZone(finalToZone, enchant, deferEntryNotification,
                entersFlipped: intent.FlippedHalf is not null, stackPower: occurrence.StackPower,
                recordsBattlefieldEntry: !occurrence.Moved.IsReversal);
        }
        else card.SetZone(finalToZone);
        if (enteringDoor is { } door) ((Permanent)card).SetDoor(door, true);
        if (faceDownLookers != null && finalToZone == ZoneType.Exile && card is Card exiledFaceDown)
        {
            exiledFaceDown.MarkExiledFaceDown(faceDownLookers);
        }

        if (finalToZone != ZoneType.Battlefield) TakeController(card, finalToZone, finalController);

        if (finalToZone == ZoneType.Battlefield && card is Permanent permanent)
        {
            // CR 613.7d — it was stamped as its zone changed (Card.Zone).
            // CR 614.1c — enters with the tapped status; not a tap (no event).
            if (intent.EntersTapped && !permanent.IsTapped)
            {
                permanent.EnterTapped();
            }
            // CR 400.7 / CR 603.6a — stamp "entered directly from library"
            // sentinel so ETB abilities (Fblthp, the Lost's draw-2 clause)
            // can check whether the card came from the library without a
            // cast (Library → Battlefield, WasCast == false). Only stamped
            // on this specific transition; cast-from-library entries use
            // WasCastFromLibrary instead.
            if (fromZone == ZoneType.Library && card is Card concreteForLibraryPlaced
                && !concreteForLibraryPlaced.WasCast)
            {
                concreteForLibraryPlaced.SetWasPlacedFromLibrary(true);
            }
            // CR 614.1c-d / 122.6 — the permanent enters WITH the counters its
            // "enters with" replacements accumulated (applied after it lands so
            // SBAs, Rule 704.5f, see the right P/T). They are put on it through
            // the counter-placement replacements (Doubling Season, Hardened
            // Scales, CR 614.12), in the order its controller chose (CR 616.1):
            // EntryCounters is the one place entry counters are placed.
            if (fromZone != ZoneType.Battlefield) permanent.BattleProtectorId = intent.BattleProtectorId;
            if (fromZone != ZoneType.Battlefield && intent.KeywordsOnEntry.Count != 0
                && permanent.Controller?.Game?.Services.Effects is { } effects)
                effects.Register(new DefinedEffect(EntryKeywords.Grant(intent.KeywordsOnEntry), Layer.Abilities, permanent));
            entryCounters = EntryCounters.Place(permanent, intent, _replacements);
        }

        MoveBetweenZones(card, fromZone, finalToZone, finalController, direct);
        if (intent is DiscardCastMove { Controller: { } discarder } discard && card is Card discarded)
            discard.Arrived(discarded, discarder);
        var result = (card as Card)?.Ref;

        // CR 400.7. Awaited new entries defer zone notifications until placement
        // is complete. A notification can move an entrant again before the call returns.
        SettledEntry? settle = null;
        if (finalToZone == ZoneType.Battlefield && card is Permanent entrant)
        {
            occurrence.Moved.EnteredTapped = entrant.IsTapped;
            if (onSettledEntry is not null) settle = new(entrant, entrant.Ref, onSettledEntry);
            onCommittedEntry?.Invoke(entrant, entrant.Ref);
        }

        intent.CompleteExile(card);
        commit.End();
        if (finalToZone is ZoneType.Stack or ZoneType.Battlefield)
            occurrence.Moved.EnteredFaceDown = FaceDownBeforeTheMove(card);
        occurrence.Moved.Arrival = card.Owner?.Game?.ObserveCard?.Invoke(card, finalToZone);
        occurrence.Moved.CompleteDeparture();
        return occurrence with { EntryCounters = entryCounters, UnlockedDoor = enteringDoor, Entry = settle, Result = result };
    }

    // Physical placement after the move and all entry choices have been committed.
    private static void MoveBetweenZones(ICard card, ZoneType fromZone, ZoneType finalToZone,
        Player? finalController, (Zone Zone, int? Index)? direct)
    {
        if (direct is { } d)
        {
            // The caller takes the card out of its source zone itself.
            if (card is Card { HeldBy: { } held } && held.Type == fromZone) held.RemoveCard(card);
            if (finalToZone == d.Zone.Type && (finalToZone != ZoneType.Battlefield || finalController == d.Zone.Player))
                d.Zone.Place(card, d.Index);
            else ((finalToZone == ZoneType.Battlefield ? finalController ?? card.Owner : card.Owner)
                    ?.Zones.GetZone(finalToZone) as Zone)?.Place(card, index: null);
        }
        else if ((card.Owner ?? ((card as Card)?.HeldBy as Zone)?.Player) is { } owner)
        {
            // Cards placed in detached player zones can lack an assigned owner.
            // CR 110.2 — it enters the battlefield on its controller's side.
            var side = finalToZone == ZoneType.Battlefield ? card.Controller ?? owner : owner;
            // A spell can be in a different seat's stack list than its owner's.
            var from = card is Card { HeldBy: Zone held } && held.Type == fromZone ? held.Player ?? owner : owner;
            from.Zones.MoveCard(card, fromZone, finalToZone, side.Zones);
        }
    }

    /// <summary>Announce one move (a batch of one, or one move of a
    /// simultaneous one, <see cref="AnnounceTogether"/>).</summary>
    private void Announce(Announcement announcement)
    {
        if (announcement.Moved.FaceDownReveal is { } reveal)
            announcement.Moved.FaceDownRevealAlreadyAnnounced = !FirstReveal(reveal);
        _eventBus?.Publish(announcement.Moved);
        if (announcement.UnlockedDoor is { } ordinal && announcement.Moved.Card is Permanent room)
            _eventBus?.Publish(new RoomDoorUnlocked(room, ordinal, false));
        // CR 122.6 / 603.2 — the counters it entered with were put on it, so
        // "counters are put on" abilities see them (#4429). After the move is
        // announced: the permanent is on the battlefield and its own triggered
        // abilities are bound (CR 603.6a).
        foreach (var (type, amount) in announcement.EntryCounters)
        {
            _eventBus?.Publish(new CounterAddedEvent((Permanent)announcement.Moved.Card, type, amount, before: 0));
        }
    }

    // CR 708.5 / 406.3 — a face-down object about to move, and who may look at
    // it: the players an exiling effect named, else its controller.
    private static FaceDownDeparture? FaceDownBeforeTheMove(ICard card)
    {
        if (card is not Card { FaceDownId: { } id } faceDown) return null;
        Player[] lookers = SeatCardView.IsExiledFaceDown(faceDown)
            ? faceDown.FaceDownExileLookers.ToArray()
            : faceDown is Permanent permanent && SeatCardView.FaceDownController(permanent) is { } controller
                ? [controller] : [];
        return new FaceDownDeparture(id, lookers);
    }

    // CR 708.9. The physical card can differ from the spell or permanent that
    // represented it, and an object's characteristics can change on reset.
    private static FaceDownReveal? RevealFaceDown(ICard card, ZoneType from, FaceDownDeparture? departure)
    {
        if (departure is null || from is not (ZoneType.Stack or ZoneType.Battlefield)
            || card is not Permanent { IsFaceDown: true }) return null;
        var print = StandsFor(card) ?? (Card)card;
        return new FaceDownReveal(departure, print.InstanceId, print.PrintedName);
    }

    internal void RevealFaceDownAtGameEnd(IEnumerable<Card> objects)
    {
        foreach (var card in objects)
            if (FaceDownRevealEvent(card, "GameEnd") is { } reveal) _eventBus?.Publish(reveal);
    }

    private CardRevealedEvent? FaceDownRevealEvent(Card card, string reason) =>
        card.Owner is { } owner
        && RevealFaceDown(card, card.Zone, FaceDownBeforeTheMove(card)) is { } reveal
        && FirstReveal(reveal)
            ? new CardRevealedEvent(card, owner, card.Zone, reason) { FaceDownReveal = reveal }
            : null;

    // The alias denotes the occurrence, even if a cost journal restores it.
    private bool FirstReveal(FaceDownReveal reveal) => (_announcedFaceDownReveals ??= []).Add(reveal.Object.Id);

    /// <summary>
    /// Move a card to a zone (automatically determines source zone).
    /// </summary>
    public void MoveCardTo(ICard card, ZoneType toZone, Player? controller = null, bool entersTapped = false)
    {
        MoveCard(card, card.Zone, toZone, controller, entersTapped);
    }

    /// <summary>
    /// PLAN 08 — async twin of <see cref="MoveCardTo"/>. Auto-determines the
    /// source zone and routes through <see cref="MoveCardAsync"/> so prompting
    /// battlefield-entry replacements await the agent off <paramref name="ctx"/>.
    /// </summary>
    public ValueTask MoveCardToAsync(
        ICard card, ZoneType toZone, ResolutionContext ctx, Player? controller = null, bool entersTapped = false)
    {
        if (card == null) throw new ArgumentNullException(nameof(card));
        return MoveCardAsync(card, card.Zone, toZone, ctx, controller, entersTapped);
    }

    private static bool IsValidZoneTransition(ZoneType from, ZoneType to) => true;
}
