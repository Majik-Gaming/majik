using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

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
    // DFC flipped to its planeswalker back (CR 712.8e)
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
        : (SourceInfo?.Source ?? Source) is Permanent { Zone: ZoneType.Battlefield } permanent && permanent.IsEffectivelyCreature();
    internal Player? RecipientController => TargetPlayer ?? TargetPermanent?.Controller;
    internal object? Target => (object?)TargetPlayer ?? TargetPermanent;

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
    /// the bus). Prevention effects are skipped for it.</summary>
    public bool CantBePrevented { get; init; }

    /// <summary>#3991 — what the rules read from the source (lifelink,
    /// deathtouch, wither, infect, its controller), captured by
    /// <see cref="DamageFunnel"/> when the damage is dealt. Null on an intent
    /// built outside the funnel.</summary>
    public DamageSourceInfo? SourceInfo { get; init; }

    /// <summary>The event of simultaneous damage this one is judged as part of (CR 120.4b); null for damage judged
    /// and dealt on its own.</summary>
    internal DamageGroup? Group { get; init; }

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
        Group is { HasValidity: true } group ? group.AvailablePrevention(shield) : shield.RemainingPool;

    internal int PreventionAmount(IFiniteDamagePrevention shield) => Math.Min(Amount, AvailablePrevention(shield));

    internal DamageIntent? ReduceByPrevention(int amount) =>
        amount == Amount ? null : this with { Amount = Amount - amount };

    internal DamageIntent? ApplyPrevention(IFiniteDamagePrevention shield)
    {
        var amount = PreventionAmount(shield);
        // CR 701.14b, 615.7. A pair canceled while a later replacement is being
        // chosen deals no damage. Only a hit whose instruction commits spends prevention.
        if (Group is { HasValidity: true } group) group.ReservePrevention(shield, amount);
        else shield.Spend(amount);
        return ReduceByPrevention(amount);
    }

    /// <summary>The life the recipient is already set to lose to other damage of the same event, which an effect that
    /// reads its life total counts (CR 120.4c).</summary>
    internal int LifeAlreadyAtStake => TargetPlayer is { } player ? Group?.LifeAtStake(player) ?? 0 : 0;
}

/// <summary>
/// CR 120.4b — one event of simultaneous damage while its replacement and prevention effects are applied, before any
/// of it is dealt (<see cref="DamageFunnel.DealTogetherAsync"/>): what waits for the damage to be dealt.
/// </summary>
internal sealed class DamageGroup(DamageValidity? validity)
{
    private List<Action>? _instead;
    private List<Action>? _afterwards;
    private Dictionary<Player, int>? _lifeAtStake;
    private List<(int Hit, Player Player, int Amount)>? _conditionalLifeAtStake;
    private List<(int Hit, IFiniteDamagePrevention Shield, int Amount)>? _prevention;
    private int _hit;

    internal bool HasValidity => validity is not null;
    internal bool CurrentHitIsValid => Includes(_hit);
    internal bool Includes(int hit) => validity?.Includes(hit) != false;
    internal void Begin(int hit) => _hit = hit;
    internal void Freeze() => validity?.Freeze();

    // Include earlier reservations in eligibility and order previews while their
    // own hits are still valid. Previewing a replacement never reserves anything.
    public int AvailablePrevention(IFiniteDamagePrevention shield)
    {
        var remaining = shield.RemainingPool;
        if (_prevention is { } uses)
            foreach (var (hit, reserved, amount) in uses)
                if (ReferenceEquals(shield, reserved) && Includes(hit)) remaining -= amount;
        return remaining;
    }

    public void ReservePrevention(IFiniteDamagePrevention shield, int amount) =>
        (_prevention ??= []).Add((_hit, shield, amount));

    public void InItsPlace(Action instead) => (_instead ??= []).Add(WhileValid(instead));

    public void Afterwards(Action rest) => (_afterwards ??= []).Add(WhileValid(rest));

    private Action WhileValid(Action action)
    {
        if (validity is null) return action;
        var hit = _hit;
        return () => { if (Includes(hit)) action(); };
    }

    public int LifeAtStake(Player player)
    {
        if (validity is null) return _lifeAtStake?.GetValueOrDefault(player) ?? 0;
        var total = 0;
        if (_conditionalLifeAtStake is { } conditional)
            foreach (var (hit, affected, amount) in conditional)
                if (affected == player && Includes(hit)) total += amount;
        return total;
    }

    /// <summary>This damage will be dealt as it stands: its replacements have been applied.</summary>
    public void Expect(object recipient, int amount, DamageSourceInfo? source)
    {
        // CR 120.3a-b — damage from an infect source takes no life.
        if (recipient is not Player player || source?.PoisonToPlayers == true) return;
        if (validity is null) (_lifeAtStake ??= [])[player] = LifeAtStake(player) + amount;
        else (_conditionalLifeAtStake ??= []).Add((_hit, player, amount));
    }

    public void DealInstead()
    {
        // Validity is frozen by the damage commit, even for fully prevented hits.
        if (_prevention is { } uses)
            foreach (var (hit, shield, amount) in uses)
                if (Includes(hit)) shield.Spend(amount);
        Run(_instead);
    }

    public void DealWhatFollows() => Run(_afterwards);

    private static void Run(List<Action>? actions)
    {
        if (actions is null) return;
        foreach (var action in actions) action();
    }
}
