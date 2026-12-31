using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Services;

namespace Majik.Core.Effects;

/// <summary>CR 122.1c. A shield counter's protections belong to the counter itself.</summary>
internal sealed class ShieldCounter : IReplacementEffect<DestroyIntent>
{
    internal static ShieldCounter Destroy { get; } = new();

    internal static DamagePrevention Damage { get; } = new();

    internal static int CountOn(Permanent target) =>
        target.ExistingPermanentState?.Counters.Count(CounterType.Shield) ?? 0;

    internal static bool Protects(object? recipient) =>
        recipient is Permanent { IsPresentOnBattlefield: true } target && CountOn(target) > 0;

    internal sealed class DamagePrevention : IIndependentDamagePrevention, IScopedDamageReplacement
    {
        public bool OneShot => false;
        public object Tag => this;
        DamageReplacementScope IScopedDamageReplacement.Scope => new(RequiresPermanentRecipient: true);

        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
            intent.Amount > 0 && intent.TargetPermanent is { } target && Protects(target)
            && (intent.Group as ForecastDamageGroup)?.HasSpentAllShieldsOn(target) != true;

        public string Instead(DamageIntent intent) => $"a shield counter is removed from {intent.TargetPermanent?.Name}";
        public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) => null;

        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history)
        {
            ApplyRider(intent);
            return null;
        }

        public void ApplyRider(DamageIntent intent) =>
            intent.AfterDamageRemoveCounters(this, intent.TargetPermanent!, CounterType.Shield, 1, oncePerEvent: true);
    }

    public bool OneShot => false;
    public object Tag => this;
    public bool Applies(DestroyIntent intent, IReadOnlyList<object> history) =>
        intent.ByEffect && Protects(intent.Target);

    public string Instead(DestroyIntent intent) => "a shield counter is removed";
    public DestroyIntent? Preview(DestroyIntent intent, IReadOnlyList<object> history) => null;

    public DestroyIntent? Replace(DestroyIntent intent, IReadOnlyList<object> history)
    {
        if (intent.Consequence is { } consequence) consequence.RemoveShield = true;
        else CountersService.Remove(intent.Target, CounterType.Shield);
        return null;
    }
}
