using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Services;

namespace Majik.Core.Effects;

/// <summary>CR 122.1c. A shield counter's protections belong to the counter itself.</summary>
internal sealed class ShieldCounter : IReplacementEffect<DestroyIntent>
{
    internal static ShieldCounter Destroy { get; } = new();

    internal static void Sync(Permanent target, bool present)
    {
        if (!present || (target.IsPresentOnBattlefield || target.IsPhasedOut))
            (target.Controller ?? target.Owner)?.Replacements?.SyncShieldCounter(target, present);
    }

    public bool OneShot => false;
    public object Tag => this;
    public bool Applies(DestroyIntent intent, IReadOnlyList<object> history) =>
        intent.ByEffect && intent.Target.IsPresentOnBattlefield && intent.Target.Counters.Count(CounterType.Shield) > 0;

    public string Instead(DestroyIntent intent) => "a shield counter is removed";
    public DestroyIntent? Preview(DestroyIntent intent, IReadOnlyList<object> history) => null;

    public DestroyIntent? Replace(DestroyIntent intent, IReadOnlyList<object> history)
    {
        if (intent.Consequence is { } consequence) consequence.RemoveShield = true;
        else CountersService.Remove(intent.Target, CounterType.Shield);
        return null;
    }
}
