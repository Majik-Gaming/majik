using System.Collections.Immutable;
using Majik.Core.Cards;
using DamageResource = (int Registration, System.Guid Card, int Incarnation);
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Services;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

// CR 614.1. Declare only necessary conditions of Applies, valid for every
// amount, history and prefix. An opaque replacement has unrestricted scope.
internal interface IScopedDamageReplacement
{
    DamageReplacementScope Scope { get; }
}

internal readonly record struct DamageReplacementScope(
    bool RequiresCreatureSource = false,
    bool RequiresCreatureRecipient = false,
    Permanent? RequiresControllerOf = null,
    bool RequiresPermanentRecipient = false);

/// <summary>
/// "Would deal damage" intent passed through <see cref="ReplacementBus"/>
/// before damage is actually applied (CR 614 + 615 prevention).
/// The recipient is one player or permanent. A permanent can qualify for
/// several recipient types.
///
/// <see cref="IsCombatDamage"/> discriminates combat damage (CR 510.1) from
/// every other damage-dealing path (spell resolution, activated/triggered
/// abilities, "ping" effects). Combat damage is stamped <c>true</c> by
/// <see cref="Majik.Core.Combat.CombatFlow"/> when it publishes the
/// per-creature damage intent during the combat damage step; every other
/// caller leaves the flag at its default <c>false</c>. Replacement effects
/// that specifically read combat damage (e.g. "If equipped creature would
/// deal combat damage, it deals double that damage instead" on Inquisitor's
/// Flail, the Fog family's "prevent all combat damage" shields) gate on
/// this flag rather than guessing from the source/target shape.
/// </summary>
public sealed record DamageIntent(
    object Source,
    int Amount,
    // #4352 — typed Permanent: damage to a land animated into a creature
    // (earthbend, a manland) is damage to a creature (CR 120.3e) and passes
    // through the same prevention and replacement effects (CR 615, 614).
    Permanent? TargetCreature = null,
    Player? TargetPlayer = null,
    // Typed Permanent (not Planeswalker) so combat damage to a creature-front
    // DFC flipped to its planeswalker back (CR 712.6d)
    // flows through the same replacement pipeline as a real planeswalker.
    Permanent? TargetPlaneswalker = null) : IReplaceableEvent
{
    public Permanent? TargetBattle { get; init; }
    internal Permanent? TargetPermanent => TargetCreature ?? TargetPlaneswalker ?? TargetBattle;
    // The funnel snapshots the source before asking for replacements. Direct bus callers may supply only a source.
    internal Player? SourceController => SourceInfo is { } info ? info.Controller : DamageSourceInfo.ControllerOf(Source);
    internal object SourceForQualities => SourceInfo is { Object: not null } explicitSource ? explicitSource : Source;
    internal IReadOnlySet<ValueObjects.ManaColor> SourceColors => Rules.ProtectionQuality.Characteristics.Colors(SourceForQualities);
    // CR 109.2, 608.2h. For a creature source, read the battlefield object as it exists or last existed.
    internal bool SourceIsCreature => SourceInfo?.LastKnown is { } departed
        ? departed.Zone == ZoneType.Battlefield && departed.DamageCharacteristics is { } qualities && qualities.Types.Contains(CardType.Creature)
        : (SourceInfo?.Source ?? Source) is Permanent { IsPresentOnBattlefield: true } permanent && permanent.IsEffectivelyCreature();
    // CR 112.1, 608.2h. A spell is a card or copy on the stack. The same card dealing damage from another zone (an ability
    // that triggers when it is cycled) is no spell; a spell that has left the stack is judged as it last existed there.
    internal bool SourceIsSpell => Proposal?.SpellTarget is not null || DamageSourceScope.Current is Spells.ISpell resolving
            && ReferenceEquals(resolving.Card, SourceInfo?.Source ?? Source)
        || (SourceInfo?.LastKnown is { } departed ? departed.Zone == ZoneType.Stack
            : (SourceInfo?.Source ?? Source) is Card { Zone: ZoneType.Stack });
    internal Player? RecipientController => TargetPlayer ?? TargetPermanent?.Controller;
    internal object? Target => (object?)TargetPlayer ?? TargetPermanent;

    internal DamageProposal? Proposal => (Group as ForecastDamageGroup)?.Proposal;

    Player? IReplaceableEvent.AffectedPlayer =>
        TargetPlayer ?? TargetPermanent?.Controller ?? TargetPermanent?.Owner;

    string IReplaceableEvent.Outcome =>
        Amount > 0 ? $"{Amount} damage is dealt to {TargetName}" : $"no damage is dealt to {TargetName}";

    string IReplaceableEvent.CancelledOutcome => $"no damage is dealt to {TargetName}";

    int IReplaceableEvent.Preference => -Amount;

    private string? TargetName => TargetPlayer?.Name ?? TargetPermanent?.Name;

    /// <summary>
    /// True when the intent was raised by combat damage assignment
    /// (CR 510.1). Combat damage is stamped <c>true</c> by
    /// <see cref="Majik.Core.Combat.CombatFlow"/>; non-combat sources
    /// (spells, activated/triggered abilities, ping effects) leave this
    /// at its default <c>false</c>.
    /// </summary>
    public bool IsCombatDamage { get; init; }

    /// <summary>CR 615.12 — "this damage can't be prevented", carried by the
    /// damage itself (as opposed to a turn-wide or static effect registered on
    /// the bus). Prevention effects cannot reduce it (CR 615.12).</summary>
    public bool CantBePrevented { get; init; }

    /// <summary>#3991 — what the rules read from the source (lifelink,
    /// deathtouch, wither, infect, its controller), captured by
    /// <see cref="DamageFunnel"/> when the damage is dealt. Null on an intent
    /// built outside the funnel.</summary>
    public DamageSourceInfo? SourceInfo { get; init; }

    /// <summary>The event of simultaneous damage this one is judged as part of (CR 120.4b); null for damage judged
    /// and dealt on its own.</summary>
    internal DamageGroup? Group { get; init; }

    // Synchronous damage scopes batch the counter riders without reserving other replacements.
    internal DamageGroup? CounterRiders { get => _dealtOrPaid as DamageGroup; init => _dealtOrPaid = value; }

    // Damage that is dealt has counter riders and damage forecast for a payment has a view, never both.
    private readonly object? _dealtOrPaid;

    /// <summary>CR 615.5 — for damage judged on its own while the game prepares a group: that group, whose reserved
    /// shields this damage cannot use.</summary>
    internal DamageGroup? Enclosing { get; init; }

    /// <summary>CR 614.6 — what a replacement does in place of this damage, as part of the event: now for damage on
    /// its own, else when all of the event is dealt.</summary>
    internal void InItsPlace<TState>(TState state, Action<TState> instead)
    {
        if (Group is null) instead(state);
        else Group.InItsPlace(() => instead(state));
    }

    /// <summary>CR 615.5 — the rest of a prevention effect, which takes place immediately after the event: now for
    /// damage on its own, else after all of the event is dealt.</summary>
    internal void Afterwards(Action rest)
    {
        if (Group is null) rest();
        else Group.Afterwards(rest);
    }

    internal int AvailablePrevention(IFiniteDamagePrevention shield) =>
        shield.RemainingPool - ((Group ?? Enclosing)?.ReservedPrevention(shield) ?? 0);

    internal void AfterDamageRemoveCounters(object rule, Permanent target, CounterType counter, int count, bool oncePerEvent)
    {
        if ((Group ?? CounterRiders) is { } group)
            group.RemoveCountersAfter(rule, target, counter, count, oncePerEvent);
        else CountersService.Remove(target, counter, count);
    }

    // A next-event redirection covers every hit of its group (CR 614.9, 120.4b).
    internal bool IsReserved(object effect) =>
        (effect is DamageRedirection ? Group?.Outer ?? Enclosing : Group ?? Enclosing)?.IsReserved(effect) == true;

    internal int PreventionAmount(IFiniteDamagePrevention shield) => Math.Min(Amount, AvailablePrevention(shield));

    internal DamageIntent? ReduceByPrevention(int amount) =>
        amount == 0 ? this : amount == Amount ? null : this with { Amount = Amount - amount };

    internal DamageIntent? ApplyPrevention(IFiniteDamagePrevention shield, int? share = null)
    {
        var amount = share ?? PreventionAmount(shield);
        // CR 701.14b, 615.7. A pair canceled while a later replacement is being
        // chosen deals no damage. Only a hit whose instruction commits spends prevention.
        if (Group is { HasValidity: true } group) group.ReservePrevention(shield, amount);
        else shield.Spend(amount);
        return ReduceByPrevention(amount);
    }

    internal PaymentDamageView? PaymentView { get => _dealtOrPaid as PaymentDamageView; init => _dealtOrPaid = value; }

    internal int LifeBeforeDamage(Player player) => (PaymentView?.LifeOf(player) ?? player.LifeTotal) - LifeAlreadyAtStake;

    /// <summary>The life the recipient is already set to lose to other damage of the same event, which an effect that
    /// reads its life total counts (CR 120.4c).</summary>
    internal int LifeAlreadyAtStake => TargetPlayer is { } player ? Group?.LifeAtStake(player) ?? 0 : 0;
}

/// <summary>The relations needed to preview a proposed block or targeted spell (CR 509.1, 601.2c).</summary>
internal sealed record DamageProposal(Permanent? Attacker = null, Permanent? Blocker = null, object? SpellTarget = null,
    bool? WasBlocked = null);

internal sealed class ForecastDamageGroup(DamageValidity validity, DamageProposal? proposal) : DamageGroup(validity)
{
    internal DamageProposal? Proposal { get; } = proposal;
    internal Func<ICard, bool>? Departed { get; init; }
    internal ImmutableSortedDictionary<DamageResource, int> UsedAtStart { get; init; } =
        ImmutableSortedDictionary<DamageResource, int>.Empty;

    internal bool HasSpentAllShieldsOn(Permanent target) =>
        Departed?.Invoke(target) == true
        || UsedAtStart.GetValueOrDefault(ReplacementBus.ShieldResource(target)) >= ShieldCounter.CountOn(target);
}

/// <summary>
/// CR 120.4b — one event of simultaneous damage while its replacement and prevention effects are applied, before any
/// of it is dealt (<see cref="DamageFunnel.DealTogetherAsync"/>): what waits for the damage to be dealt.
/// </summary>
internal class DamageGroup(DamageValidity? validity) : IDisposable
{
    private ReplacementBus? _bus;
    private DamageGroup? _outer;
    private List<Action>? _instead;
    private List<Action>? _afterwards;
    private Dictionary<Player, int>? _lifeAtStake;
    private List<Preparation>? _preparations;
    private Preparation? _current;
    private Destination _destination;
    private Destination _original;
    private HashSet<int>? _abandoned;
    private int _hit;
    private int _order;

    protected int Order => _order;
    protected virtual void ResetPreventionOrder() { }
    internal virtual (int Minimum, DamageIntent Later) PreventionShare(DamageIntent hit, FiniteDamageShield shield, int maximum,
        IReadOnlyList<object> history) => (maximum, hit);
    private int _readyCount;

    internal DamageGroup? Outer => _outer;
    internal bool HasValidity => validity is not null;
    internal bool CurrentHitIsValid => Includes(_hit) && _destination.IsPresent
        && (_current?.Redirected != true || _original.IsPresent && _destination.CanReceiveDamage);
    internal bool Includes(int hit) => validity?.Includes(hit) != false && _abandoned?.Contains(hit) != true;

    /// <summary>Until the result is disposed, this is the group <paramref name="bus"/>'s game prepares. Groups nest:
    /// a replacement can cause damage of its own.</summary>
    internal IDisposable? EnterPreparation(ReplacementBus? bus)
    {
        _outer = bus?.PreparingDamage;
        if (validity is null || bus is null) return null;
        _bus = bus;
        bus.PreparingDamage = this;
        return this;
    }

    void IDisposable.Dispose()
    {
        _bus!.PreparingDamage = _outer;
        _outer = null;
    }

    internal void Begin(int hit, int order, int readyCount, object recipient)
    {
        _hit = hit;
        _order = order;
        _readyCount = readyCount;
        _current = null;
        _destination = default;
        TrackRecipient(recipient);
        _original = _destination;
    }

    internal void TrackRecipient(object? recipient)
    {
        if (validity is null || ReferenceEquals(recipient, _destination.Target)) return;
        _destination = new Destination(recipient, (recipient as Card)?.Ref);
        if (_current is { } current) current.Destination = _destination;
    }

    internal DamageRedirection? RedirectChoice(Player? chooser, DamageMatch match)
    {
        if (chooser is null || _preparations is null) return null;
        foreach (var entry in _preparations)
            if (entry.Redirections is { } redirects && IsLive(entry))
                foreach (var (player, effect) in redirects)
                    if (chooser == player && effect.Match == match) return effect;
        return null;
    }

    internal void RememberRedirect(Player? chooser, DamageRedirection effect)
    {
        var entry = Current();
        entry.Redirected = true;
        if (chooser is not null && RedirectChoice(chooser, effect.Match) is null)
            (entry.Redirections ??= []).Add((chooser, effect));
    }

    internal void Freeze() => validity?.Freeze();

    // CR 120.4b, 616.1. A later hit can have used or been offered a different
    // replacement because of an earlier hit. If that reservation goes away,
    // judge the affected suffix again in its original APNAP order.
    internal bool PreparationInvalidated => FirstInvalidated() is not null;

    internal (int Order, int ReadyCount)? Rewind()
    {
        if (FirstInvalidated() is not { } invalid) return null;
        // CR 800.4a. A redirected destination can leave even when both original fighters stay.
        foreach (var entry in _preparations!)
            if (!entry.Destination.IsPresent && !entry.Redirected) (_abandoned ??= []).Add(entry.Hit);
        _preparations!.RemoveAll(entry => entry.Order >= invalid.Order);
        _current = null;
        ResetPreventionOrder();
        return (invalid.Order, invalid.ReadyCount);
    }

    private Preparation? FirstInvalidated()
    {
        if (_preparations is { } preparations)
            foreach (var entry in preparations)
                if (entry.CanAffectLaterHits && !IsLive(entry)) return entry;
        return null;
    }

    private bool IsLive(Preparation entry) => Includes(entry.Hit) && entry.Destination.IsPresent
        && (!entry.Redirected || entry.Original.IsPresent && entry.Destination.CanReceiveDamage);

    // CR 615.5, 615.7. A rider can cause a fresh event while its parent's shields are reserved.
    // Until the parent commits or abandons the reservation, those points are unavailable to either event.
    internal int ReservedPrevention(IFiniteDamagePrevention shield)
    {
        var reservedPoints = _outer?.ReservedPrevention(shield) ?? 0;
        if (_preparations is { } preparations)
            foreach (var entry in preparations)
                if (entry.Prevention is { } uses && IsLive(entry))
                    foreach (var (reserved, amount) in uses)
                        if (ReferenceEquals(shield, reserved)) reservedPoints += amount;
        return reservedPoints;
    }

    public void ReservePrevention(IFiniteDamagePrevention shield, int amount)
    {
        if (amount > 0) (Current().Prevention ??= []).Add((shield, amount));
    }

    internal bool IsReserved(object effect)
    {
        if (_preparations is { } preparations)
            foreach (var entry in preparations)
                if (entry.OneShots is { } uses && IsLive(entry))
                    foreach (var (candidate, _) in uses)
                        if (ReferenceEquals(candidate, effect)) return true;
        return _outer?.IsReserved(effect) == true;
    }

    internal void ReserveUse(object effect, Action consume) => (Current().OneShots ??= []).Add((effect, consume));

    public void InItsPlace(Action instead)
    {
        if (validity is null) (_instead ??= []).Add(instead);
        else (Current().Instead ??= []).Add(instead);
    }

    public void Afterwards(Action rest)
    {
        if (validity is null) (_afterwards ??= []).Add(rest);
        else (Current().Afterwards ??= []).Add(rest);
    }

    internal void RemoveCountersAfter(object rule, Permanent target, CounterType counter, int count, bool oncePerEvent) =>
        (Current().CounterRemovals ??= []).Add((rule, target, target.Ref, counter, count, oncePerEvent));

    private Preparation Current()
    {
        if (_current is not null) return _current;
        _current = new Preparation(_hit, _order, _readyCount, _original) { Destination = _destination };
        (_preparations ??= []).Add(_current);
        return _current;
    }

    public int LifeAtStake(Player player)
    {
        if (validity is null) return _lifeAtStake?.GetValueOrDefault(player) ?? 0;
        var total = 0;
        if (_preparations is { } preparations)
            foreach (var entry in preparations)
                if (entry.Life is { } loss && loss.Player == player && IsLive(entry)) total += loss.Amount;
        return total;
    }

    /// <summary>This damage will be dealt as it stands: its replacements have been applied.</summary>
    public void Expect(object recipient, int amount, DamageSourceInfo? source)
    {
        // CR 120.3a-b — damage from an infect source takes no life.
        if (recipient is not Player player || source?.PoisonToPlayers == true) return;
        if (validity is null) (_lifeAtStake ??= [])[player] = LifeAtStake(player) + amount;
        else Current().Life = (player, amount);
    }

    public void DealInstead()
    {
        Run(_instead);
        if (_preparations is not { } preparations) return;
        // CR 615.5. Spend committed shields before side effects or riders
        // can start a new damage event. Fully prevented hits commit too.
        foreach (var entry in preparations)
        {
            if (!entry.Destination.IsPresent) (_abandoned ??= []).Add(entry.Hit);
            if (!IsLive(entry)) continue;
            if (entry.Prevention is { } points)
                foreach (var (shield, amount) in points) shield.Spend(amount);
            if (entry.OneShots is { } uses)
                foreach (var (_, consume) in uses) consume();
        }
        foreach (var entry in preparations)
            if (Includes(entry.Hit)) Run(entry.Instead);
    }

    public void DealWhatFollows()
    {
        Run(_afterwards);
        if (_preparations is not { } preparations) return;
        Dictionary<(object Rule, Permanent Target, ObjectRef Exact, CounterType Counter), int>? removals = null;
        foreach (var entry in preparations)
            if (IsLive(entry) && entry.CounterRemovals is { } counters)
                foreach (var (rule, target, exact, counter, count, oncePerEvent) in counters)
                {
                    removals ??= [];
                    var key = (rule, target, exact, counter);
                    removals[key] = oncePerEvent ? count : removals.GetValueOrDefault(key) + count;
                }

        if (removals is { Count: > 0 })
        {
            using var change = Primitives.Fx.ChangeTogether(removals.Keys.First().Target);
            foreach (var ((_, target, exact, counter), count) in removals)
                if (target.IsPresentOnBattlefield && target.Ref == exact) CountersService.Remove(target, counter, count);
        }
        foreach (var entry in preparations)
            if (Includes(entry.Hit)) Run(entry.Afterwards);
    }

    private sealed class Preparation(int hit, int order, int readyCount, Destination original)
    {
        public Destination Original { get; } = original;
        public int Hit { get; } = hit;
        public int Order { get; } = order;
        public int ReadyCount { get; } = readyCount;
        public Destination Destination { get; set; }
        public List<(IFiniteDamagePrevention Shield, int Amount)>? Prevention { get; set; }
        public List<(object Effect, Action Consume)>? OneShots { get; set; }
        public (Player Player, int Amount)? Life { get; set; }
        public List<Action>? Instead { get; set; }
        public List<Action>? Afterwards { get; set; }
        public List<(object Rule, Permanent Target, ObjectRef Exact, CounterType Counter, int Count, bool OncePerEvent)>? CounterRemovals { get; set; }
        public List<(Player Chooser, DamageRedirection Effect)>? Redirections { get; set; }
        public bool Redirected { get; set; }
        public bool CanAffectLaterHits => Prevention is not null || OneShots is not null || Life is not null || Redirected;
    }

    private readonly record struct Destination(object? Target, ObjectRef? Object)
    {
        internal bool CanReceiveDamage => Target is Player || Target is Permanent permanent && DamageFunnel.IsDamageablePermanent(permanent);

        public bool IsPresent => Target switch
        {
            Player player => player.IsInGame,
            Permanent permanent when Object is { } exact =>
                permanent.IsPresentOnBattlefield && TrackedObject.StillNames(permanent, exact),
            _ => true,
        };
    }

    private static void Run(List<Action>? actions)
    {
        if (actions is null) return;
        foreach (var action in actions) action();
    }
}
