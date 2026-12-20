namespace Majik.Core.Effects;

/// <summary>
/// CR 615 — "Prevent the next N damage that would be dealt to any target
/// this turn." Maintains a per-turn pool of damage points (<see cref="RemainingPool"/>).
/// Each incoming <see cref="DamageIntent"/> is reduced by
/// <c>min(intent.Amount, RemainingPool)</c>; when the pool hits 0 the
/// shield expires and stops applying. If the pool isn't drained before
/// cleanup, <see cref="IEndOfTurnExpirable"/> drops the shield anyway.
///
/// Backs cards in the Healing Salve / Hold at Bay / Mending Hands /
/// Shieldmate's Blessing family — single shield, no target-side filter
/// (the oracle text says "any target", and the shield happily soaks the
/// first qualifying damage intent regardless of who's getting hit).
///
/// CR 615.1 — when a replacement effect reads "prevent the next N", the
/// pool is shared across whatever damage events arrive in registration
/// order; that's the behavior here.
/// </summary>
public sealed class PreventNextNDamageToAnyTargetShield
    : IFiniteDamagePrevention, IEndOfTurnExpirable, IReplacementSource
{
    /// <inheritdoc />
    public Majik.Core.Cards.ICard? Source { get; }

    /// <summary>CR 616.1 — two shields that both apply are used up
    /// differently by each order, so an order says how much of this one it
    /// uses.</summary>
    public string? Instead(DamageIntent intent) =>
        $"{Source?.Name ?? "a shield"} prevents {intent.PreventionAmount(this)}";

    /// <summary>What the shield would let through; none of it is used up.</summary>
    public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) =>
        intent.ReduceByPrevention(intent.PreventionAmount(this));

    /// <summary>Damage points still available to prevent.</summary>
    public int RemainingPool { get; private set; }

    public PreventNextNDamageToAnyTargetShield(int amount, Majik.Core.Cards.ICard? source = null)
    {
        Source = source;
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        RemainingPool = amount;
    }

    public bool OneShot => false;
    public object? Tag => this;  // fires once per intent
    public bool ExpiresAtEndOfTurn => true;

    public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
        intent.AvailablePrevention(this) > 0 && intent.Amount > 0;

    public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) => intent.ApplyPrevention(this);

    void IFiniteDamagePrevention.Spend(int amount) => RemainingPool -= amount;
}
