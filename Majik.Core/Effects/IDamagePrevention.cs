namespace Majik.Core.Effects;

/// <summary>
/// #3892 — CR 615: a replacement effect that PREVENTS damage (as opposed to
/// one that modifies it, CR 614). Every prevention shield and protection's
/// standing damage prevention (<see cref="ProtectionDamagePrevention"/>)
/// implement it, so "damage can't be prevented" (CR 615.12) can skip all of
/// them in one place on the <see cref="ReplacementBus"/>.
/// </summary>
public interface IDamagePrevention : IReplacementEffect<DamageIntent>
{
}

/// <summary>CR 615.5, 615.12. The part that still happens when the matched damage cannot be prevented.</summary>
internal interface IIndependentDamagePrevention : IDamagePrevention
{
    void ApplyRider(DamageIntent intent);
}

/// <summary>CR 615.7. A fixed amount of prevention available across damage events.</summary>
internal interface IFiniteDamagePrevention : IDamagePrevention
{
    int RemainingPool { get; }
    void Spend(int amount);
}
