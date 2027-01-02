using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;

namespace Majik.Core.Effects;

/// <summary>One damage of a <see cref="DamageFunnel.DealTogetherAsync"/> call: what is dealt it, how much, and the
/// source when it is not the resolving object's (CR 120.1).</summary>
internal readonly record struct DamageToDeal(object Recipient, int Amount, object? Source = null, ObjectRef? SourceObject = null)
{
    internal bool CantBePrevented { get; init; }
}

/// <summary>Optional validity of whole instructions that contribute hits to one damage event.</summary>
internal sealed record DamageValidity(Func<int, bool> Includes, Action Freeze)
{
    // CR 800.4a. A spell or ability that leaves the stack while a replacement asks cannot deal its batch.
    internal static DamageValidity? ForResolution(ResolutionContext context, bool mayAskForShield = false)
    {
        // A controller-free effect cannot lose its controller. Protection alone never suspends damage.
        if (context.Controller is not { } controller || !mayAskForShield && controller.Replacements?.Has<DamageIntent>() != true)
            return null;
        var stack = ResolvingGame.Stack(context, built: null);
        var resolving = stack?.ResolvingStillOnStack;
        return new(_ => !controller.HasLost
            && (resolving is null || ReferenceEquals(resolving, stack!.ResolvingStillOnStack)), static () => { });
    }
}

/// <summary>
/// #3991 — the one damage funnel (CR 120). Every damage event, combat and
/// noncombat, comes here once:
/// <list type="number">
///   <item>the source is the explicit one when the caller has it, otherwise
///   the source of the spell or ability resolving on this flow
///   (<see cref="DamageSourceScope"/>, CR 120.1, 120.7). Damage with no
///   determinable source is reported (<see cref="DamageWithoutSourceEvent"/>)
///   and dealt unreplaced, never silently given a null source;</item>
///   <item>a <see cref="DamageIntent"/> carrying combat or noncombat and what
///   the rules read from the source (<see cref="DamageSourceInfo"/>) goes
///   through the game's <see cref="ReplacementBus"/> once (CR 614, 615). An
///   intent the caller already filtered is marked and not filtered again;</item>
///   <item>the result is dealt: marked damage, -1/-1 counters (wither, infect),
///   loyalty, life loss or poison (infect, toxic), with deathtouch and lifelink
///   (CR 120.3, 702.2b, 702.15b, 702.80a, 702.90b-c, 702.164c).</item>
/// </list>
/// Returns the damage dealt (0 when it was prevented). Simultaneous damage is one call of
/// <see cref="DealTogetherAsync"/> (CR 120.4, 510.2).
/// </summary>
public static class DamageFunnel
{
    private static readonly AsyncLocal<int> Depth = new();

    /// <summary>True while the funnel is dealing damage on this flow. Damage
    /// marked on a creature outside it went around the funnel.</summary>
    public static bool Dealing => Depth.Value > 0;

    private static readonly AsyncLocal<SimultaneousDamage?> Open = new();

    /// <summary>
    /// CR 119.9, 702.15b — damage dealt at the same time. While the returned scope is open, the life a lifelink source's
    /// damage gives is one life-gaining event per source however many
    /// creatures, planeswalkers and players it damaged; it is gained (as
    /// replaced) and announced when the scope closes, after the damage events.
    /// A permanent dealt damage by several sources has one recipient occurrence
    /// in the same scope (CR 120.4, 603.2). A scope opened inside another one does nothing.
    /// </summary>
    public static IDisposable Simultaneously()
    {
        if (Open.Value is not null) return SimultaneousDamage.Nested;
        var scope = new SimultaneousDamage();
        Open.Value = scope;
        return scope;
    }

    private sealed class SimultaneousDamage : IDisposable
    {
        public static readonly IDisposable Nested = new NestedScope();
        private readonly List<(Player Controller, object Source, ObjectRef? Object, int Amount)> _gains = new();
        private readonly List<(IEventBus Bus, Player Controller, Player Damaged, List<Permanent> Creatures,
            List<CreatureCombatHit> Hits)> _combatHits = [];
        private OrderedDictionary<ReceiptKey, Receipt>? _receipts;
        private WatchedDamageBatch? _watched;
        private bool _closed;
        private ContinuousEffectsService.SimultaneousChange? _change;
        private DamageGroup? _counterRiders;

        internal DamageGroup CounterRiders => _counterRiders ??= new DamageGroup(null);

        public void Include(object target) => _change ??= Primitives.Fx.ChangeTogether(target);

        public WatchedDamageBatch.Packet? Observe(object target, RecipientKinds kinds, object? source, DamageSourceInfo? info,
            int amount, bool combat, IEventBus? events) =>
            ObserveDamage(ref _receipts, ref _watched, target, kinds, source, info, amount, combat, events);

        public void RecordHit(IEventBus bus, Player controller, Player damaged, Permanent creature, CreatureCombatHit hit)
        {
            foreach (var (b, c, d, creatures, hits) in _combatHits)
                if (ReferenceEquals(b, bus) && ReferenceEquals(c, controller) && ReferenceEquals(d, damaged))
                {
                    if (!creatures.Contains(creature)) creatures.Add(creature);
                    hits.Add(hit);
                    return;
                }
            _combatHits.Add((bus, controller, damaged, [creature], [hit]));
        }

        public void Add(Player controller, object source, ObjectRef? named, int amount)
        {
            for (var i = 0; i < _gains.Count; i++)
            {
                var (c, s, obj, a) = _gains[i];
                if (ReferenceEquals(c, controller) && ReferenceEquals(s, source) && obj == named)
                {
                    _gains[i] = (c, s, obj, a + amount);
                    return;
                }
            }
            _gains.Add((controller, source, named, amount));
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            Open.Value = null;
            using var change = _change;
            _counterRiders?.DealWhatFollows();
            foreach (var hit in _combatHits)
                hit.Bus.Publish(new CreaturesHitPlayer(hit.Controller, hit.Damaged, hit.Creatures) { Hits = hit.Hits });
            PublishReceipts(_receipts);
            TriggerManager.PublishDamageAmount(_watched);
            foreach (var (controller, _, _, amount) in _gains)
                controller.AnnounceLifeChange(controller.ApplyLifeGain(amount));
        }

        private sealed class NestedScope : IDisposable
        {
            public void Dispose() { }
        }
    }

    private readonly record struct ReceiptKey(TriggerManager Triggers, ObjectRef Object, bool Receiving, bool Combat);
    private readonly record struct Receipt(List<TriggerMatch> Matches, int Amount);

    // Replacements have set the amount and recipient. Capture the instance and its abilities before applying the
    // damage result, which can itself publish events (for example, the counters from wither; CR 120.4, 702.80a).
    private static WatchedDamageBatch.Packet? ObserveDamage(ref OrderedDictionary<ReceiptKey, Receipt>? receipts,
        ref WatchedDamageBatch? watched, object target, RecipientKinds kinds,
        object? source, DamageSourceInfo? info, int amount, bool combat, IEventBus? events)
    {
        if (!CanBeDealt(target, amount) || kinds == RecipientKinds.None && target is not Player) return null;
        var triggers = DamageTriggers(target, events);
        if (triggers is null) return null;

        var occurrence = triggers.HasWatchedDamage
            ? triggers.CaptureDamage(ref watched, WatchedDamageHit.Of(target, source, info, amount, combat)) : null;
        ObserveSelfDamage(ref receipts, target, source, info, amount, combat, triggers);
        return occurrence;
    }

    private static void ObserveSelfDamage(ref OrderedDictionary<ReceiptKey, Receipt>? receipts, object target,
        RecipientKinds kinds, object? source, DamageSourceInfo? info, int amount, bool combat, IEventBus? events)
    {
        if (!CanBeDealt(target, amount) || kinds == RecipientKinds.None && target is not Player) return;
        if (DamageTriggers(target, events) is { } triggers)
            ObserveSelfDamage(ref receipts, target, source, info, amount, combat, triggers);
    }

    private static TriggerManager? DamageTriggers(object target, IEventBus? events) =>
        (events as EventBus)?.ZoneTriggers ?? PlayerAffected(target)?.Game?.Services.Triggers;

    private static void ObserveSelfDamage(ref OrderedDictionary<ReceiptKey, Receipt>? receipts, object target,
        object? source, DamageSourceInfo? info, int amount, bool combat, TriggerManager triggers)
    {
        if (triggers.HasDamageReceivedListeners && target is Permanent recipient)
            RecordReceipt(ref receipts, triggers, recipient, recipient.Ref, receiving: true, combat, amount);
        if (triggers.HasDamageDealtListeners && source is Permanent dealer
            && dealer.IsPresentOnBattlefield && (info?.Object is not { } instance || instance == dealer.Ref))
            RecordReceipt(ref receipts, triggers, dealer, dealer.Ref, receiving: false, combat, amount);
    }

    private static void RecordReceipt(ref OrderedDictionary<ReceiptKey, Receipt>? receipts, TriggerManager triggers, Permanent bearer,
        ObjectRef instance, bool receiving, bool combat, int amount)
    {
        var key = new ReceiptKey(triggers, instance, receiving, combat);
        if (receipts is not null && receipts.TryGetValue(key, out var previous))
        {
            receipts[key] = previous with { Amount = previous.Amount + amount };
            return;
        }
        if (triggers.CaptureDamage(bearer, instance, receiving, combat) is { } matches)
            (receipts ??= new()).Add(key, new Receipt(matches, amount));
    }

    private static void PublishReceipts(OrderedDictionary<ReceiptKey, Receipt>? receipts)
    {
        if (receipts is null) return;
        foreach (var (key, receipt) in receipts)
            key.Triggers.PublishDamageAmount(receipt.Matches, receipt.Amount);
    }

    /// <summary>Deal <paramref name="amount"/> damage to
    /// <paramref name="target"/> (a creature, planeswalker, other permanent or
    /// player).</summary>
    public static int Deal(
        object target,
        int amount,
        object? source = null,
        bool combat = false,
        ReplacementBus? bus = null,
        bool alreadyFiltered = false,
        IEventBus? events = null,
        bool spell = false,
        bool firstStrike = false) =>
        DealWithResult(target, amount, source, combat, bus, alreadyFiltered, events, spell, firstStrike).Amount;

    /// <summary>Deals damage and returns the recipient and amount after replacements (CR 120.4).</summary>
    internal static (int Amount, object? Recipient) DealWithResult(
        object target,
        int amount,
        object? source = null,
        bool combat = false,
        ReplacementBus? bus = null,
        bool alreadyFiltered = false,
        IEventBus? events = null,
        bool spell = false,
        bool firstStrike = false,
        DamageSourceInfo? rememberedSource = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!CanBeDealt(target, amount)) return default;

        // CR 120.3. The counters, life loss and lifelink of this damage share
        // one duration checkpoint, including the gains deferred by a group.
        var group = Open.Value;
        group?.Include(target);
        using var changeTogether = group is null ? Primitives.Fx.ChangeTogether(target) : null;
        source ??= DamageSourceScope.SourceOf(DamageSourceScope.Current);
        var info = rememberedSource ?? (source is null ? null : DamageSourceInfo.Of(source));
        DamageGroup? judged = null;
        if (source is null)
        {
            ReportWithoutSource(target, amount);
        }
        else if (!alreadyFiltered)
        {
            bus ??= BusFor(target);
            if (bus is not null)
            {
                var intent = IntentFor(target, amount, source, combat, info!);
                if (intent is not null)
                {
                    if (bus.PreparingDamage is { } enclosing) intent = intent with { Enclosing = enclosing };
                    if (bus.HasCounterDamagePrevention(target))
                    {
                        var riders = group?.CounterRiders ?? (judged = new DamageGroup(null));
                        riders.Begin(0, 0, 0, target);
                        intent = intent with { CounterRiders = riders };
                    }
                    var replaced = bus.Apply(intent);
                    if (replaced is null || replaced.Amount <= 0)
                    {
                        judged?.DealWhatFollows();
                        return default;
                    }
                    amount = replaced.Amount;
                    // A replacement may redirect the damage (CR 614.9, 616).
                    target = replaced.Target ?? target;
                }
            }
        }

        var dealt = Commit(target, amount, source, combat, info, events, spell, firstStrike);
        judged?.DealWhatFollows();
        return dealt;
    }

    /// <summary>
    /// <see cref="DealTogetherAsync"/> for one recipient: damage a resolving spell or ability deals, with the
    /// replacement step awaited (CR 120.4, 614.5, 615, 616). The source is the resolving object's
    /// (<see cref="DamageSourceScope"/>) unless <paramref name="source"/> names one.
    /// </summary>
    internal static async ValueTask<(int Amount, object? Recipient)> DealWithResultAsync(
        object target,
        int amount,
        ResolutionContext context,
        object? source = null,
        IEventBus? events = null,
        bool spell = false) =>
        (await DealTogetherAsync([new DamageToDeal(target, amount, source)], context, events, spell)
            .ConfigureAwait(false))[0];

    /// <summary>CR 510.2 — deal the complete assignment for one combat damage step.</summary>
    internal static async ValueTask DealTogetherAsync(
        IReadOnlyList<AssignedCombatDamage> assigned, GameContext view, IPlayerAgent? activeAgent,
        IEventBus events, ReplacementBus replacements, bool firstStrike, CancellationToken ct)
    {
        if (assigned.Count == 0) return;
        if (assigned.Count == 1 && !replacements.MayReplaceDamageTo(assigned[0].Target))
        {
            // A single hit with only standing protection needs neither a buffer nor a question context.
            var hit = assigned[0];
            using var together = Simultaneously();
            view.ActivePlayer.Game?.Combat?.MarkDamageStepDealt();
            DealWithResult(hit.Target, hit.Amount, hit.Source, combat: true, bus: replacements,
                alreadyFiltered: !Rules.Protection.IsProtectedFrom(hit.Target, hit.Source), events: events,
                firstStrike: firstStrike);
            return;
        }

        var damage = new DamageToDeal[assigned.Count];
        for (var i = 0; i < assigned.Count; i++)
        {
            var hit = assigned[i];
            damage[i] = new DamageToDeal(hit.Target, hit.Amount, hit.Source, hit.Source.Ref);
        }

        // CR 616.1 — replacement choices belong to this turn-based action.
        var context = ResolutionContext.For(view.ActivePlayer, activeAgent, view.AtStep(StepStateType.CombatDamage), null, ct);
        await DealTogetherAsync(damage, context, events, replacements: replacements,
            combat: true, firstStrike: firstStrike).ConfigureAwait(false);
    }

    /// <summary>
    /// CR 120.4, 510.2 — damage from one instruction or one combat damage step is one event. Every
    /// replacement and prevention effect is applied first, recipient by recipient in the APNAP order of whoever
    /// orders them (CR 101.4, 616.1), through <see cref="ReplacementBus.ApplyAsync{TIntent}"/> and the resolution
    /// <paramref name="context"/>: whoever is asked is asked before any damage is dealt, and no effect of one
    /// recipient's damage is there to change what applies to another's. Then all of it is dealt; then it is
    /// recorded and announced, so whatever reads an event of it finds every recipient already dealt its damage
    /// (CR 603.2, 603.10a). One lifelink source gains life once (CR 119.9, 702.15b). State-based actions wait for
    /// the turn-based action or resolution to end (CR 704.3, 704.4).
    /// <para>
    /// For noncombat damage, each recipient gets one entry at its position in <paramref name="damage"/>: the recipient and amount the
    /// replacements left, or the default when it was dealt none (prevented, not a legal recipient, or gone by the
    /// time the damage was dealt: CR 800.4a, 400.7). Two entries for the same recipient still retain their individual
    /// sources. An ability that only asks whether that permanent was dealt damage sees one occurrence.
    /// </para>
    /// </summary>
    /// <param name="replacements">The bus to ask, for an effect built with one; else the recipient's game's.</param>
    internal static async ValueTask<(int Amount, object? Recipient)[]> DealTogetherAsync(
        IReadOnlyList<DamageToDeal> damage,
        ResolutionContext context,
        IEventBus? events = null,
        bool spell = false,
        ReplacementBus? replacements = null,
        DamageValidity? validity = null,
        bool combat = false,
        bool firstStrike = false)
    {
        ArgumentNullException.ThrowIfNull(damage);
        ArgumentNullException.ThrowIfNull(context);
        (int Amount, object? Recipient)[] results = combat ? [] : new (int, object?)[damage.Count];
        var hasShieldRecipient = false;
        for (var i = 0; i < damage.Count && !hasShieldRecipient; i++)
            hasShieldRecipient = ShieldCounter.Protects(damage[i].Recipient);
        var plainCombat = combat && replacements is not null && !replacements.Has<DamageIntent>() && !hasShieldRecipient;

        // What deals it, how much and to which objects are all read before anyone is asked anything.
        var hits = new List<Hit>(damage.Count);
        var resolving = DamageSourceScope.SourceOf(DamageSourceScope.Current);
        object? read = null;
        ObjectRef? readObject = null;
        DamageSourceInfo? info = null;
        for (var i = 0; i < damage.Count; i++)
        {
            var (recipient, amount, named, namedObject) = damage[i];
            ArgumentNullException.ThrowIfNull(recipient, nameof(damage));
            if (recipient is Spells.IllegalTarget || !CanBeDealt(recipient, amount)) continue;
            var source = named ?? resolving;
            if (!ReferenceEquals(source, read) || namedObject != readObject)
            {
                read = source;
                readObject = namedObject;
                info = namedObject is { } exact ? named is Card card ? DamageSourceInfo.Of(card, exact) : null
                    : source is null ? null : DamageSourceInfo.Of(source);
            }
            if (namedObject.HasValue && info is null) continue;
            hits.Add(new Hit(i, recipient, plainCombat ? null : Cards.TrackedObject.Of(recipient as Permanent),
                amount, info?.Source ?? source, info) { CantBePrevented = damage[i].CantBePrevented });
        }

        if (plainCombat)
        {
            // CR 702.16e, 615.12. Protection is a standing rule effect even with no registered damage
            // replacements. There are no decisions or reservations to prepare in this case.
            hits.RemoveAll(hit => PreventedByProtection(hit, replacements!));
            context.Controller.Game?.Combat?.MarkDamageStepDealt();
            Commit(hits, null, results, events, spell, combat, firstStrike);
            return results;
        }

        if (combat)
        {
            // CR 506.4, 800.4a — a departure can remove a source from combat by ending a control effect.
            var game = context.Controller.Game;
            var departures = game?.DepartureCount;
            validity = new(index => damage[index] is { Source: Permanent { IsPresentOnBattlefield: true } source }
                && source.Ref == damage[index].SourceObject
                && (game?.DepartureCount == departures || game?.Combat?.IsAttackingOrBlocking(source) == true),
                static () => { });
        }

        var bus = replacements ?? BusFor(context.Controller);
        var ready = new List<Hit>(hits.Count);
        var ordered = InApnapOrder(hits, context);
        DamageGroup judged = bus?.HasFiniteDamageShield() == true
            ? new DamageGroupWithFiniteShields(validity ?? DamageValidity.ForResolution(context) ?? new(static _ => true, static () => { }),
                ordered, bus, combat)
            : new DamageGroup(validity ?? (bus?.HasDamageRedirection() == true || hasShieldRecipient
                ? DamageValidity.ForResolution(context, hasShieldRecipient) ?? new(static _ => true, static () => { }) : null));
        using (judged.EnterPreparation(bus))
        {
            for (var order = 0; order < ordered.Count;)
            {
                var hit = ordered[order];
                // Whoever was asked took time: the recipient may be gone (CR 800.4a, 400.7).
                if (hit.CanStillBeDealt && judged.Includes(hit.Index))
                {
                    judged.Begin(hit.Index, order, ready.Count, hit.Recipient);
                    if (await PrepareHitAsync(hit, judged, context, replacements, combat).ConfigureAwait(false) is { } next
                        && judged.Includes(hit.Index))
                    {
                        judged.Expect(next.Recipient, next.Amount, next.Info);
                        ready.Add(next);
                    }
                }
                if (judged.Rewind() is { } rewind)
                {
                    ready.RemoveRange(rewind.ReadyCount, ready.Count - rewind.ReadyCount);
                    order = rewind.Order;
                }
                else order++;
            }
        }

        if (combat)
        {
            // CR 104.1 — the last opponent can leave during a replacement question.
            if (context.Controller.Game is { PlayersInGame.Count: < 2 }) return results;
            // APNAP orders the decisions. The announcements still follow the combat assignments.
            ready.Sort(static (left, right) => left.Index.CompareTo(right.Index));
            context.Controller.Game?.Combat?.MarkDamageStepDealt();
        }
        Commit(ready, judged, results, events, spell, combat, firstStrike);
        judged.DealWhatFollows();
        return results;
    }

    private static bool PreventedByProtection(Hit hit, ReplacementBus bus) =>
        hit.Source is { } source
        && Rules.Protection.IsProtectedFrom(hit.Recipient, hit.Info?.Object is not null ? hit.Info : source)
        && (bus.Suppressors.Count == 0
            || IntentFor(hit.Recipient, hit.Amount, source, combat: true, hit.Info) is { } intent
                && !bus.CantBePrevented(intent));

    private static async ValueTask<Hit?> PrepareHitAsync(
        Hit hit, DamageGroup judged, ResolutionContext context, ReplacementBus? replacements, bool combat)
    {
        if (hit.Source is null)
        {
            ReportWithoutSource(hit.Recipient, hit.Amount);
            return hit;
        }
        if ((replacements ?? BusFor(hit.Recipient)) is not { } bus
            || IntentFor(hit.Recipient, hit.Amount, hit.Source, combat, hit.Info!) is not { } intent)
            return hit;

        // CR 614.9, 616. The replacement can redirect the damage or remove it.
        // Its effects on the game are staged while the players may be asked.
        var replaced = await bus.ApplyAsync(intent with { Group = judged, CantBePrevented = hit.CantBePrevented }, context)
            .ConfigureAwait(false);
        if (replaced is null || replaced.Amount <= 0) return null;
        var target = replaced.Target ?? hit.Recipient;
        return hit with
        {
            Amount = replaced.Amount,
            Recipient = target,
            Object = ReferenceEquals(target, hit.Recipient) ? hit.Object : Cards.TrackedObject.Of(target as Permanent),
        };
    }

    /// <summary>One damage of a group: its place in the caller's list, and what was read of it.</summary>
    internal readonly record struct Hit(
        int Index, object Recipient, Cards.TrackedObject? Object, int Amount, object? Source, DamageSourceInfo? Info)
    {
        internal bool CantBePrevented { get; init; }
        public bool CanStillBeDealt => Object?.IsGone != true && CanBeDealt(Recipient, Amount);
    }

    // CR 101.4, 616.1 — the player affected, or the controller of the object affected, orders its replacements.
    private static IReadOnlyList<Hit> InApnapOrder(List<Hit> hits, ResolutionContext context)
    {
        if (hits.Count < 2 || (context.Controller?.Game?.Players ?? context.Game?.AllPlayers) is not { } seats) return hits;
        return Services.ApnapOrdering.By(hits, static hit => PlayerAffected(hit.Recipient), seats,
            Services.ApnapOrdering.ActiveAmong(seats));
    }

    // CR 120.4b-d — all of it is dealt at once. Nothing here waits for anyone.
    private static void Commit(
        List<Hit> ready, DamageGroup? judged, (int Amount, object? Recipient)[] results, IEventBus? events,
        bool spell, bool combat, bool firstStrike)
    {
        if (ready.Count == 0 && judged is null) return;

        using var together = Simultaneously();
        var group = Open.Value!;
        if (judged is not null)
        {
            judged.Freeze();
            if (judged.HasValidity)
                ready.RemoveAll(hit => !hit.CanStillBeDealt || !judged.Includes(hit.Index));
            else
                ready.RemoveAll(static hit => !hit.CanStillBeDealt);
        }
        // What each recipient is, read before any counter goes on or comes off (CR 120.4c).
        var kinds = new RecipientKinds[ready.Count];
        for (var i = 0; i < ready.Count; i++)
        {
            group.Include(ready[i].Recipient);
            if (ready[i].Recipient is Permanent permanent) kinds[i] = RecipientKindsOf(permanent);
        }

        // What a replacement does in place of damage is part of the event (CR 614.6).
        judged?.DealInstead();
        var combatPrices = combat && ready.Any(hit => TracksCombatPrice(hit.Recipient))
            ? ready.Select(hit => hit.Recipient is Player ? Costs.CombatPriceSource.Of(hit.Source, hit.Info) : null).ToArray()
            : null;
        var lifeChanges = new List<LifeChangedEvent>();
        var dealt = new int[ready.Count];
        // Each instruction has its own recipient totals, even inside another damage scope.
        OrderedDictionary<ReceiptKey, Receipt>? receipts = null;
        WatchedDamageBatch? watched = null;
        WatchedDamageBatch.Packet?[]? occurrences = null;
        if (ready.Count != 0 && DamageTriggers(ready[0].Recipient, events) is { HasWatchedDamage: true } watchers)
        {
            // CR 120.4b. Read the complete event before any result of damage can change a watcher or a subject.
            for (var i = 0; i < ready.Count; i++)
            {
                var hit = ready[i];
                if (!CanBeDealt(hit.Recipient, hit.Amount) || kinds[i] == RecipientKinds.None && hit.Recipient is not Player)
                    continue;
                if (watchers.CaptureDamage(ref watched,
                        WatchedDamageHit.Of(hit.Recipient, hit.Source, hit.Info, hit.Amount, combat)) is { } occurrence)
                    (occurrences ??= new WatchedDamageBatch.Packet?[ready.Count])[i] = occurrence;
            }
        }
        for (var i = 0; i < ready.Count; i++)
        {
            var hit = ready[i];
            ObserveSelfDamage(ref receipts, hit.Recipient, kinds[i], hit.Source, hit.Info, hit.Amount, combat, events);
            dealt[i] = Mark(hit.Recipient, kinds[i], hit.Amount, hit.Source, combat, hit.Info, lifeChanges);
        }
        // CR 608.2h — the turn's history of damage has all of it before anything is announced.
        for (var i = 0; i < ready.Count; i++)
        {
            if (dealt[i] <= 0) continue;
            Record(ready[i].Source, ready[i].Recipient, dealt[i], combat, ready[i].Info?.Controller, ready[i].Info?.Object,
                combatPrices?[i]);
            if (!combat) results[ready[i].Index] = (dealt[i], ready[i].Recipient);
        }
        // CR 120.3 — one damage event per recipient and source.
        for (var i = 0; i < ready.Count; i++)
            if (dealt[i] > 0)
                Publish(ready[i].Source, ready[i].Recipient, dealt[i], combat, spell, events, firstStrike, ready[i].Info,
                    occurrences?[i]);
        PublishReceipts(receipts);
        TriggerManager.PublishDamageAmount(watched);
        // CR 120.3a — then the life the damage took, and (as the group closes) the life it gave.
        foreach (var change in lifeChanges) change.Player.AnnounceLifeChange(change);
    }

    private static Player? PlayerAffected(object target) => target switch
    {
        Player player => player,
        ICard card => card.Controller ?? card.Owner,
        _ => null,
    };

    /// <summary>Whether <paramref name="amount"/> damage can still be dealt to <paramref name="target"/>.</summary>
    private static bool CanBeDealt(object target, int amount) =>
        amount > 0
        && target is not Player { HasLost: true } // CR 800.4a — left the game
        // CR 120.1 / 400.7 — damage is dealt to permanents. A reference to one
        // that has left (Walking Ballista pinging itself, dead from paying the
        // cost) is to an object that no longer exists.
        // CR 702.26b — a phased-out permanent is treated as though it does not exist.
        && target is not Permanent { HasLeftTheBattlefield: true } and not Permanent { IsPhasedOut: true };

    /// <summary>Deals one damage the replacements left, records and announces it: the commit of the synchronous entry.</summary>
    private static (int Amount, object? Recipient) Commit(
        object target, int amount, object? source, bool combat, DamageSourceInfo? info,
        IEventBus? events, bool spell, bool firstStrike)
    {
        var lifeChanges = new List<LifeChangedEvent>(2);
        var kinds = target is Permanent permanent ? RecipientKindsOf(permanent) : RecipientKinds.None;
        OrderedDictionary<ReceiptKey, Receipt>? receipt = null;
        WatchedDamageBatch? watched = null;
        var occurrence = Open.Value is { } group ? group.Observe(target, kinds, source, info, amount, combat, events)
            : ObserveDamage(ref receipt, ref watched, target, kinds, source, info, amount, combat, events);
        var price = combat && TracksCombatPrice(target) ? Costs.CombatPriceSource.Of(source, info) : null;
        var dealt = Mark(target, kinds, amount, source, combat, info, lifeChanges);

        // #5774 — and before it, so whatever reads the event finds it in the turn's history.
        if (dealt > 0) Record(source, target, dealt, combat, info?.Controller, combatPrice: price);
        // CR 120.3 — one damage event per funnel call, published here, so a
        // "deals damage" / "is dealt damage" trigger does not depend on which
        // code dealt the damage.
        if (dealt > 0) Publish(source, target, dealt, combat, spell, events, firstStrike, info, occurrence);
        PublishReceipts(receipt);
        TriggerManager.PublishDamageAmount(watched);
        // CR 120.3a, 702.15b — then the life the damage took and gave, each its
        // own event (CR 119.9): what a reader of the log sees caused first.
        foreach (var change in lifeChanges) change.Player.AnnounceLifeChange(change);
        return dealt > 0 ? (dealt, target) : default;
    }

    private static int Mark(
        object target, RecipientKinds kinds, int amount, object? source, bool combat, DamageSourceInfo? info,
        List<LifeChangedEvent> lifeChanges)
    {
        Depth.Value++;
        try
        {
            return Apply(target, kinds, amount, source, combat, info, lifeChanges);
        }
        finally
        {
            Depth.Value--;
        }
    }

    /// <summary>
    /// CR 903.10a — the game counts the combat damage each commander deals to
    /// each player. Counted here, where the damage is dealt, so it is the
    /// amount and the player left after prevention, replacement and
    /// redirection (CR 614, 615). Being a commander is the card's (CR 903.3).
    /// The loss is a state-based action (CR 704.6c).
    /// </summary>
    private static void CountCommanderDamage(object? source, Player player, int dealt)
    {
        if (source is ICard card && player.Game?.Commanders is { } commanders && commanders.IsCommander(card))
            commanders.NoteCombatDamage(card, player, dealt);
    }

    /// <summary>
    /// #5774 — the turn's history of damage, which "dealt damage by this creature this turn" and
    /// the like read. Its source is an object (CR 400.7): the permanent or spell the source is
    /// now, or, for a source that has moved on since the resolving ability named it or since it
    /// left the battlefield, the object it was (CR 608.2h).
    /// </summary>
    private static void Record(
        object? source, object target, int dealt, bool combat, Player? controller, ObjectRef? named = null,
        Costs.CombatPriceSource? combatPrice = null)
    {
        var card = source as Card;
        var targetPlayer = target as Player;
        var targetCard = target as Card;
        // CR 903.10a — the amount left after replacements is counted before damage is announced.
        if (combat && targetPlayer is not null) CountCommanderDamage(source, targetPlayer, dealt);
        if (card is null && targetPlayer is null) return;
        if (targetPlayer is null && targetCard is null) return;
        var turn = (targetPlayer ?? targetCard!.Controller ?? targetCard.Owner)?.Game?.Services.TurnState;
        turn?.RecordDamage(new DamageDealt(
            named ?? card?.ObjectMeant(DamageSourceScope.ObjectOf(DamageSourceScope.Current)) ?? default,
            targetPlayer?.Id, targetCard?.Ref, dealt, combat)
        {
            UnknownSource = card is null,
            SourceController = controller?.Id,
        }, combatPrice);
    }

    private static bool TracksCombatPrice(object recipient) =>
        recipient is Player player && player.Game?.Services.TurnState.TracksCombatPrices == true;

    /// <summary>Builds a player hit without dealing damage or publishing the event.</summary>
    internal static CombatDamageDealtEvent PlayerHit(Permanent attacker, Player target, int dealt, bool firstStrike = false) =>
        new CombatDamageDealtEvent(attacker, target, dealt, firstStrike);

    /// <summary>The <see cref="DamageDealtEvent"/> for damage the funnel dealt
    /// (a <see cref="CombatDamageDealtEvent"/> for combat damage).</summary>
    private static void Publish(
        object? source, object target, int dealt, bool combat, bool spell, IEventBus? events, bool firstStrike,
        DamageSourceInfo? info, WatchedDamageBatch.Packet? packet)
    {
        var targetPlayer = target as Player;
        var targetCard = target as ICard;
        var player = targetPlayer ?? targetCard?.Controller ?? targetCard?.Owner;
        events ??= EventBusRegistry.Get(player) ?? EventBusRegistry.Default;
        if (events is null) return;

        // The bus dispatches on the published type: publish the concrete one.
        var occurrence = DamageEvent(source, target, dealt, combat, spell, firstStrike, info);
        if (packet is not null) packet.Event = occurrence;
        if (occurrence is CombatDamageDealtEvent combatEvent && source is Permanent attacker)
        {
            events.Publish(combatEvent);
            if (targetPlayer is not null && attacker.IsEffectivelyCreature() && attacker.Controller is { } controller)
            {
                var hit = new CreatureCombatHit(attacker.Ref, attacker.GetEffectiveSubtypes(), dealt);
                if (Open.Value is { } group) group.RecordHit(events, controller, targetPlayer, attacker, hit);
                else events.Publish(new CreaturesHitPlayer(controller, targetPlayer, [attacker]) { Hits = [hit] });
            }
        }
        else if (occurrence is not null) events.Publish(occurrence);
    }

    private static DamageDealtEvent? DamageEvent(object? source, object target, int dealt, bool combat, bool spell,
        bool firstStrike, DamageSourceInfo? info)
    {
        if (combat && source is Permanent attacker)
            return target is Player player ? PlayerHit(attacker, player, dealt, firstStrike)
                : new CombatDamageDealtEvent(attacker, target as ICard, dealt, firstStrike);

        var sourceCard = source as ICard;
        // The payload has a player slot for a command-zone source's controller.
        var sourcePlayer = sourceCard is null ? source as Player ?? (source as Emblem)?.Controller : null;
        if (sourceCard is null && sourcePlayer is null) return null; // reported as DamageWithoutSourceEvent
        return new DamageDealtEvent(sourceCard, sourcePlayer, target as ICard, target as Player, dealt,
            spell || info?.Object is null && IsSpell(sourceCard) ? DamageType.Spell : DamageType.Ability)
        { ExplicitSource = info is { Object: not null } or { Source: Emblem } ? info : null };
    }

    // A spell's damage: an instant or sorcery card (its source while it
    // resolves, CR 608.2h); any other card's damage is from it or its ability.
    private static bool IsSpell(ICard? card) =>
        card is not null && (CurrentCharacteristics.HasType(card, Cards.Types.CardType.Instant) || CurrentCharacteristics.HasType(card, Cards.Types.CardType.Sorcery));

    /// <summary>The intent for a target, or null for a shape the bus does not
    /// key on (a permanent that is not a creature, planeswalker or battle).</summary>
    public static DamageIntent? IntentFor(object target, int amount, object source, bool combat, DamageSourceInfo? info = null)
    {
        info ??= DamageSourceInfo.Of(source);
        DamageIntent? intent = target switch
        {
            // CR 120.3 — a permanent is a recipient of each kind it is now (CR 613.1d, 712.6d), whatever class the
            // engine built it as: a creature that is also a planeswalker (such as a transformed card made a
            // creature) is one recipient of both, in this one intent. A permanent that is none of them
            // (a plain artifact) is no recipient the bus keys on.
            Permanent p when RecipientKindsOf(p) is var kinds && kinds != RecipientKinds.None
                => new DamageIntent(
                    source, amount,
                    TargetCreature: kinds.HasFlag(RecipientKinds.Creature) ? p : null,
                    TargetPlaneswalker: kinds.HasFlag(RecipientKinds.Planeswalker) ? p : null)
                { TargetBattle = kinds.HasFlag(RecipientKinds.Battle) ? p : null },
            Player pl => new DamageIntent(source, amount, TargetPlayer: pl),
            _ => null,
        };
        return intent is null ? null : intent with
        {
            IsCombatDamage = combat,
            SourceInfo = info,
        };
    }

    /// <summary>What damage is to a permanent (CR 120.3c, 120.3e, 120.3h): each of these it is as the damage is dealt.</summary>
    [Flags]
    private enum RecipientKinds
    {
        None = 0,
        /// <summary>Marked damage, or -1/-1 counters from a wither or infect source (CR 120.3d, 120.3e).</summary>
        Creature = 1,
        /// <summary>Loyalty counters removed (CR 120.3c).</summary>
        Planeswalker = 2,
        /// <summary>Defense counters removed (CR 120.3h).</summary>
        Battle = 4,
    }

    /// <summary>
    /// Read the current type line (CR 613.1d, 712.6d). Printed loyalty alone does
    /// not make a permanent a planeswalker (CR 205.1a).
    /// </summary>
    internal static bool IsDamageablePermanent(Permanent permanent) => RecipientKindsOf(permanent) != RecipientKinds.None;

    private static RecipientKinds RecipientKindsOf(Permanent p)
    {
        var types = CurrentCharacteristics.Types(p);
        var kinds = RecipientKinds.None;
        if (types.Contains(CardType.Creature)) kinds |= RecipientKinds.Creature;
        if (types.Contains(CardType.Planeswalker)) kinds |= RecipientKinds.Planeswalker;
        if (types.Contains(CardType.Battle)) kinds |= RecipientKinds.Battle;
        return kinds;
    }

    private static int Apply(
        object target, RecipientKinds kinds, int amount, object? source, bool combat, DamageSourceInfo? info,
        List<LifeChangedEvent> lifeChanges)
    {
        switch (target)
        {
            case Player p:
                if (p.HasLost) return 0;
                // CR 120.3 — record damage (Bloodthirst etc.) before applying.
                p.RecordDamageDealt(amount);
                // CR 702.90b — infect: poison counters instead of life loss.
                var poison = 0;
                if (info?.PoisonToPlayers == true) poison = amount;
                else if (p.ApplyLifeLoss(amount) is { } lost) lifeChanges.Add(lost);
                // CR 120.3, 702.164c — toxic: combat damage also gives its
                // total toxic value, to the player dealt it (CR 120.3g).
                if (combat) poison += info?.Toxic ?? 0;
                if (poison > 0) p.AddPoisonCounters(poison, putBy: info?.Controller, byEffect: false);
                break;
            case Permanent p:
                if (kinds == RecipientKinds.None) return 0; // CR 120.1a
                ApplyToPermanent(p, kinds, amount, info);
                break;
            default:
                return 0;
        }

        // CR 702.15b — damage dealt by a source with lifelink causes its
        // controller to gain that much life, combat or not. Damage dealt at
        // once by one source is one gain (CR 119.9; see Simultaneously).
        if (info is { Lifelink: true, Controller: { } controller })
        {
            if (Open.Value is { } simultaneous && source is not null)
                simultaneous.Add(controller, source, info.Object, amount);
            else if (controller.ApplyLifeGain(amount) is { } gained)
                lifeChanges.Add(gained);
        }
        return amount;
    }

    /// <summary>
    /// CR 120.3, 120.4c — take all the results for the same recipient. Read its types before
    /// removing any counters, since removing one can change what the permanent is.
    /// </summary>
    private static void ApplyToPermanent(Permanent p, RecipientKinds kinds, int amount, DamageSourceInfo? info)
    {
        if (kinds.HasFlag(RecipientKinds.Battle))
            Services.CountersService.Remove(p, Counters.CounterType.Defense, amount); // CR 120.3h, 310.6
        if (kinds.HasFlag(RecipientKinds.Planeswalker))
            Services.CountersService.Remove(p, Counters.CounterType.Loyalty, amount); // CR 120.3c, 306.8

        if (!kinds.HasFlag(RecipientKinds.Creature))
        {
            p.RecordDamageDealt(amount);
            return;
        }

        if (info?.MinusCountersToCreatures == true)
        {
            // CR 120.3d, 702.80a, 702.90c — replacing the counters does not undo the damage.
            p.RecordDamageDealt(amount);
            Services.CountersService.Add(
                p, Counters.CounterType.MinusOneMinusOne, amount, replacements: null, byEffect: false,
                putBy: info.Controller);
        }
        else
            p.MarkDamage(amount); // CR 120.3e, 120.6 — also records the damage.
        MarkDeathtouch(p, info);
    }

    // CR 702.2b / 704.5h — any nonzero damage from a deathtouch source.
    private static void MarkDeathtouch(Permanent p, DamageSourceInfo? info)
    {
        if (info?.Deathtouch == true) p.MarkedForDestructionByDeathtouch = true;
    }

    /// <summary>
    /// CR 615.12 — "Damage can't be prevented this turn" (Skullcrack, Stomp,
    /// Wild Slash with ferocious): registers the turn-long suppression on the
    /// game's replacement bus. The bus is <paramref name="bus"/>, else the one
    /// of <paramref name="controller"/>, else the one of the resolving spell's
    /// controller.
    /// </summary>
    public static void DamageCantBePreventedThisTurn(ReplacementBus? bus = null, Player? controller = null)
    {
        controller ??= DamageSourceInfo.ControllerOf(DamageSourceScope.SourceOf(DamageSourceScope.Current));
        bus ??= controller is null ? null : Services.ZoneServiceRegistry.Get(controller)?.Replacements;
        bus?.RegisterSuppressor(new DamageCantBePreventedThisTurn());
    }

    private static ReplacementBus? BusFor(object? target)
    {
        var player = target switch
        {
            Player pl => pl,
            ICard c => c.Controller ?? c.Owner,
            _ => null,
        };
        return Services.ZoneServiceRegistry.Get(player)?.Replacements;
    }

    private static void ReportWithoutSource(object target, int amount)
    {
        var player = target switch
        {
            Player pl => pl,
            ICard c => c.Controller ?? c.Owner,
            _ => null,
        };
        (EventBusRegistry.Get(player) ?? EventBusRegistry.Default)?.Publish(
            new DamageWithoutSourceEvent(target, amount, Environment.StackTrace));
    }
}

/// <summary>#3991 — damage was dealt with no determinable source: no spell or
/// ability was resolving and the caller named none. A guard failure, reported
/// so a real game can flag it; the damage is dealt unreplaced.</summary>
public sealed class DamageWithoutSourceEvent(object target, int amount, string where) : GameEvent
{
    public object Target { get; } = target;
    public int Amount { get; } = amount;
    public string Where { get; } = where;
}

/// <summary>#3991 — damage was marked on a permanent outside
/// <see cref="DamageFunnel"/>, so no replacement or source rule saw it.</summary>
public sealed class DamageOutsideFunnelEvent(object target, int amount, string where) : GameEvent
{
    public object Target { get; } = target;
    public int Amount { get; } = amount;
    public string Where { get; } = where;
}
