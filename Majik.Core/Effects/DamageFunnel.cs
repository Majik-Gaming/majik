using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Effects;

/// <summary>
/// #3991 — the one damage funnel (CR 120). Every damage event, combat and
/// noncombat, comes here once:
/// <list type="number">
///   <item>the source is the explicit one when the caller has it, otherwise
///   the source of the spell or ability resolving on this flow
///   (<see cref="DamageSourceScope"/>, CR 609.7 / 120.1). Damage with no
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
/// Returns the damage dealt (0 when it was prevented).
/// </summary>
public static class DamageFunnel
{
    private static readonly AsyncLocal<int> Depth = new();

    /// <summary>True while the funnel is dealing damage on this flow. Damage
    /// marked on a creature outside it went around the funnel.</summary>
    public static bool Dealing => Depth.Value > 0;

    private static readonly AsyncLocal<SimultaneousDamage?> Open = new();

    /// <summary>
    /// CR 510.2, 119.9, 702.15b — damage dealt at the same time (combat
    /// damage). While the returned scope is open, the life a lifelink source's
    /// damage gives is one life-gaining event per source however many
    /// creatures, planeswalkers and players it damaged; it is gained (as
    /// replaced) and announced when the scope closes, after the damage events.
    /// A scope opened inside another one does nothing.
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
        private readonly List<(Player Controller, object Source, int Amount)> _gains = new();
        private readonly List<(IEventBus Bus, Player Controller, Player Damaged, List<Permanent> Creatures)> _combatHits = [];
        private bool _closed;
        private ContinuousEffectsService.SimultaneousChange? _change;

        public void Include(object target) => _change ??= Primitives.Fx.ChangeTogether(target);

        public void RecordHit(IEventBus bus, Player controller, Player damaged, Permanent creature)
        {
            foreach (var (b, c, d, creatures) in _combatHits)
                if (ReferenceEquals(b, bus) && ReferenceEquals(c, controller) && ReferenceEquals(d, damaged))
                {
                    if (!creatures.Contains(creature)) creatures.Add(creature);
                    return;
                }
            _combatHits.Add((bus, controller, damaged, [creature]));
        }

        public void Add(Player controller, object source, int amount)
        {
            for (var i = 0; i < _gains.Count; i++)
            {
                var (c, s, a) = _gains[i];
                if (ReferenceEquals(c, controller) && ReferenceEquals(s, source))
                {
                    _gains[i] = (c, s, a + amount);
                    return;
                }
            }
            _gains.Add((controller, source, amount));
        }

        public void Dispose()
        {
            if (_closed) return;
            _closed = true;
            Open.Value = null;
            using var change = _change;
            foreach (var hit in _combatHits)
                hit.Bus.Publish(new CreaturesHitPlayer(hit.Controller, hit.Damaged, hit.Creatures));
            foreach (var (controller, _, amount) in _gains)
                controller.AnnounceLifeChange(controller.ApplyLifeGain(amount));
        }

        private sealed class NestedScope : IDisposable
        {
            public void Dispose() { }
        }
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
        bool firstStrike = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!CanBeDealt(target, amount)) return default;

        // CR 120.3. The counters, life loss and lifelink of this damage share
        // one duration checkpoint, including the gains deferred by a group.
        var group = Open.Value;
        group?.Include(target);
        using var changeTogether = group is null ? Primitives.Fx.ChangeTogether(target) : null;
        source ??= DamageSourceScope.SourceOf(DamageSourceScope.Current);
        var info = source is null ? null : DamageSourceInfo.Of(source);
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
                    var replaced = bus.Apply(intent);
                    if (replaced is null || replaced.Amount <= 0) return default;
                    amount = replaced.Amount;
                    // A replacement may redirect the damage (CR 615.8, 616).
                    target = replaced.Target ?? target;
                }
            }
        }

        return Commit(target, amount, source, combat, info, events, spell, firstStrike);
    }

    /// <summary>
    /// Damage a resolving spell or ability deals, with the replacement step awaited (CR 120.4, 614.5, 615, 616): the
    /// bus is asked once, through <see cref="ReplacementBus.ApplyAsync{TIntent}"/> and the resolution
    /// <paramref name="context"/>, so a player who has to order two replacements of this damage is asked and the
    /// resolution waits for the answer, with no damage dealt in the meantime. What is dealt is committed once, after
    /// the answer, to the recipient and amount the replacements left, by the code the synchronous entry commits with.
    /// The source is the resolving object's (<see cref="DamageSourceScope"/>) unless <paramref name="source"/> names one.
    /// </summary>
    internal static async ValueTask<(int Amount, object? Recipient)> DealWithResultAsync(
        object target,
        int amount,
        ResolutionContext context,
        object? source = null,
        IEventBus? events = null,
        bool spell = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(context);
        if (target is Spells.IllegalTarget || !CanBeDealt(target, amount)) return default;

        source ??= DamageSourceScope.SourceOf(DamageSourceScope.Current);
        var info = source is null ? null : DamageSourceInfo.Of(source);
        if (source is null)
        {
            ReportWithoutSource(target, amount);
        }
        else if (BusFor(target) is { } bus && IntentFor(target, amount, source, combat: false, info!) is { } intent)
        {
            // No change checkpoint is held while a player may be asked.
            var replaced = await bus.ApplyAsync(intent, context).ConfigureAwait(false);
            if (replaced is null || replaced.Amount <= 0) return default;
            amount = replaced.Amount;
            // A replacement may redirect the damage (CR 615.8, 616).
            target = replaced.Target ?? target;
            // Whoever was asked took time: the recipient may be gone (CR 800.4a, 400.7).
            if (!CanBeDealt(target, amount)) return default;
        }

        var group = Open.Value;
        group?.Include(target);
        using var changeTogether = group is null ? Primitives.Fx.ChangeTogether(target) : null;
        return Commit(target, amount, source, combat: false, info, events, spell, firstStrike: false);
    }

    /// <summary>Whether <paramref name="amount"/> damage can still be dealt to <paramref name="target"/>.</summary>
    private static bool CanBeDealt(object target, int amount) =>
        amount > 0
        && target is not Player { HasLost: true } // CR 800.4a — left the game
        // CR 120.1 / 400.7 — damage is dealt to permanents. A reference to one
        // that has left (Walking Ballista pinging itself, dead from paying the
        // cost) is to an object that no longer exists.
        && target is not Permanent { HasLeftTheBattlefield: true };

    /// <summary>Deals the damage the replacements left, records and announces it. The one commit of both entries.</summary>
    private static (int Amount, object? Recipient) Commit(
        object target, int amount, object? source, bool combat, DamageSourceInfo? info,
        IEventBus? events, bool spell, bool firstStrike)
    {
        int dealt;
        var lifeChanges = new List<LifeChangedEvent>(2);
        Depth.Value++;
        try
        {
            dealt = Apply(target, amount, source, combat, info, lifeChanges);
        }
        finally
        {
            Depth.Value--;
        }

        // CR 903.10a — before the damage is announced, so whatever reads the
        // event sees the total that includes it.
        if (combat && dealt > 0 && target is Player hit) CountCommanderDamage(source, hit, dealt);
        // #5774 — and before it, so whatever reads the event finds it in the turn's history.
        if (dealt > 0) Record(source, target, dealt, combat);
        // CR 120.3 — one damage event per funnel call, published here, so a
        // "deals damage" / "is dealt damage" trigger does not depend on which
        // code dealt the damage.
        if (dealt > 0) Publish(source, target, dealt, combat, spell, events, firstStrike);
        // CR 120.3a, 702.15b — then the life the damage took and gave, each its
        // own event (CR 119.9): what a reader of the log sees caused first.
        foreach (var change in lifeChanges) change.Player.AnnounceLifeChange(change);
        return dealt > 0 ? (dealt, target) : default;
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
    private static void Record(object? source, object target, int dealt, bool combat)
    {
        var card = source as Card;
        var targetPlayer = target as Player;
        var targetCard = target as Card;
        if (card is null && targetPlayer is null) return;
        if (targetPlayer is null && targetCard is null) return;
        var turn = (targetPlayer ?? targetCard!.Controller ?? targetCard.Owner)?.Game?.Services.TurnState;
        turn?.RecordDamage(new DamageDealt(
            card?.ObjectMeant(DamageSourceScope.ObjectOf(DamageSourceScope.Current)) ?? default,
            targetPlayer?.Id, targetCard?.Ref, dealt, combat) { UnknownSource = card is null });
    }

    /// <summary>The <see cref="DamageDealtEvent"/> for damage the funnel dealt
    /// (a <see cref="CombatDamageDealtEvent"/> for combat damage).</summary>
    private static void Publish(
        object? source, object target, int dealt, bool combat, bool spell, IEventBus? events, bool firstStrike)
    {
        var targetPlayer = target as Player;
        var targetCard = target as ICard;
        var player = targetPlayer ?? targetCard?.Controller ?? targetCard?.Owner;
        events ??= EventBusRegistry.Get(player) ?? EventBusRegistry.Default;
        if (events is null) return;

        var sourceCard = source as ICard;
        // The source is the card; a player is named only when no card is.
        var sourcePlayer = sourceCard is null ? source as Player : null;
        if (sourceCard is null && sourcePlayer is null) return; // no source: reported as DamageWithoutSourceEvent

        // The bus dispatches on the published type: publish the concrete one.
        if (combat && source is Permanent attacker)
        {
            events.Publish(targetPlayer is not null
                ? new CombatDamageDealtEvent(attacker, targetPlayer, dealt, firstStrike)
                : new CombatDamageDealtEvent(attacker, targetCard, dealt, firstStrike));
            if (targetPlayer is not null && attacker.IsEffectivelyCreature() && attacker.Controller is { } controller)
            {
                if (Open.Value is { } group) group.RecordHit(events, controller, targetPlayer, attacker);
                else events.Publish(new CreaturesHitPlayer(controller, targetPlayer, [attacker]));
            }
        }
        else
            events.Publish(new DamageDealtEvent(sourceCard, sourcePlayer, targetCard, targetPlayer, dealt,
                spell || IsSpell(sourceCard) ? DamageType.Spell : DamageType.Ability));
    }

    // A spell's damage: an instant or sorcery card (its source while it
    // resolves, CR 608.2h); any other card's damage is from it or its ability.
    private static bool IsSpell(ICard? card) =>
        card is not null && (CurrentTypes.HasType(card, Cards.Types.CardType.Instant) || CurrentTypes.HasType(card, Cards.Types.CardType.Sorcery));

    /// <summary>The intent for a target, or null for a shape the bus does not
    /// key on (a permanent that is neither a creature nor a planeswalker).</summary>
    public static DamageIntent? IntentFor(object target, int amount, object source, bool combat, DamageSourceInfo? info = null)
    {
        info ??= DamageSourceInfo.Of(source);
        DamageIntent? intent = target switch
        {
            // CR 120.3 — a permanent is a recipient of each kind it is now (CR 613.1d, 711), whatever class the
            // engine built it as: a creature that is also a planeswalker (Kaito, or a transformed card made a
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
    /// The one reading of what a permanent is, as a recipient of damage: from its current types (CR 613.1d), the
    /// planeswalker class and a loyalty body (CR 711) alike, never from the C# class alone. A creature front face
    /// that has transformed into its planeswalker face is not a creature (CR 712.8e) unless an effect makes it one.
    /// </summary>
    private static RecipientKinds RecipientKindsOf(Permanent p)
    {
        var kinds = RecipientKinds.None;
        if (p.IsEffectivelyCreature()) kinds |= RecipientKinds.Creature;
        if (p.IsEffectivePlaneswalker()) kinds |= RecipientKinds.Planeswalker;
        if (p.IsBattle) kinds |= RecipientKinds.Battle;
        return kinds;
    }

    private static int Apply(object target, int amount, object? source, bool combat, DamageSourceInfo? info, List<LifeChangedEvent> lifeChanges)
    {
        // CR 120.3h also applies when the Battle has another card type.
        if (target is Permanent { IsBattle: true } battle)
            Services.CountersService.Remove(battle, Counters.CounterType.Defense, amount);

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
                // total toxic value, to the player dealt it (CR 614.9).
                if (combat) poison += info?.Toxic ?? 0;
                if (poison > 0) p.AddPoisonCounters(poison, putBy: info?.Controller, byEffect: false);
                break;
            case Permanent p:
                ApplyToPermanent(p, amount, info);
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
                simultaneous.Add(controller, source, amount);
            else if (controller.ApplyLifeGain(amount) is { } gained)
                lifeChanges.Add(gained);
        }
        return amount;
    }

    /// <summary>
    /// CR 120.3 — the results of damage to a permanent, one for each kind of recipient it is now
    /// (<see cref="RecipientKindsOf"/>), so a permanent that is several takes all of them from the one event:
    /// a planeswalker loses that much loyalty (120.3c); a creature has -1/-1 counters put on it by a wither or
    /// infect source (120.3d, 702.80a, 702.90c) and otherwise the damage is marked on it (120.3e), and a source with
    /// deathtouch has it destroyed (702.2b, 704.5h). The defense a battle loses (120.3h) is taken off before.
    /// A permanent that is none of them keeps the damage marked, as before.
    /// </summary>
    private static void ApplyToPermanent(Permanent p, int amount, DamageSourceInfo? info)
    {
        var kinds = RecipientKindsOf(p);
        // It was dealt damage whatever it is (CR 120.3, "was dealt damage this turn").
        p.RecordDamageDealt(amount);
        if (kinds.HasFlag(RecipientKinds.Planeswalker))
            p.RemoveTransientLoyalty(amount);
        if (kinds.HasFlag(RecipientKinds.Creature) || (kinds & (RecipientKinds.Planeswalker | RecipientKinds.Battle)) == 0)
        {
            if (info?.MinusCountersToCreatures == true)
                // The counters are put on it, so they can be replaced (CR 614.1a); the damage was dealt either way.
                Services.CountersService.Add(
                    p, Counters.CounterType.MinusOneMinusOne, amount, replacements: null, byEffect: false,
                    putBy: info?.Controller);
            else
                p.MarkDamage(amount);
            MarkDeathtouch(p, info);
        }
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

    private static ReplacementBus? BusFor(object target)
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
