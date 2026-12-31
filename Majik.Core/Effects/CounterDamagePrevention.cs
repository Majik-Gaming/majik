using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Services;

namespace Majik.Core.Effects;

/// <summary>CR 615.5, 615.12. Prevent a hit and remove counters after the damage event.</summary>
internal sealed class CounterDamagePrevention(Permanent target, CounterType counter, bool requiresCounter, bool removePerPoint = false)
    : IIndependentDamagePrevention, IScopedDamageReplacement
{
    internal Permanent Target { get; } = target;
    internal CounterType Counter { get; } = counter;
    internal bool RemovePerPoint { get; } = removePerPoint;
    internal bool RequiresCounter { get; } = requiresCounter;

    public bool OneShot => false;
    public object Tag => this;
    DamageReplacementScope IScopedDamageReplacement.Scope => new(RequiresPermanentRecipient: true);

    public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
        intent.Amount > 0 && ReferenceEquals(intent.TargetPermanent, Target) && Target.IsPresentOnBattlefield
        && (!RequiresCounter || Target.Counters.Count(Counter) > 0);

    public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) => null;
    public string Instead(DamageIntent intent) => $"a {Counter.Name} counter is removed from {Target.Name}";

    public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history)
    {
        ApplyRider(intent);
        return null;
    }

    public void ApplyRider(DamageIntent intent) =>
        intent.AfterDamageRemoveCounters(this, RemovePerPoint ? intent.Amount : 1);

    internal void Remove(int amount) => CountersService.Remove(Target, Counter, amount);
}
