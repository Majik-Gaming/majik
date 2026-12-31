namespace Majik.Core.Effects;

/// <summary>Test fixture for effects that share one pool across unrelated recipients.</summary>
public sealed class UnboundFinitePrevention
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

    public UnboundFinitePrevention(int amount, Majik.Core.Cards.ICard? source = null)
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
