namespace Majik.Core.Effects;

internal sealed class DamageGroupWithFiniteShields(DamageValidity validity, IReadOnlyList<DamageFunnel.Hit> order,
    ReplacementBus replacements, bool combat) : DamageGroup(validity)
{
    private int? _departureCount;
    private Dictionary<object, FutureHits>? _future;

    protected override void ResetPreventionOrder() => _future = null;

    // Each future hit is indexed once, until a departure invalidates the index.
    internal override (int Minimum, DamageIntent Later) PreventionShare(DamageIntent hit, FiniteDamageShield shield, int maximum,
        IReadOnlyList<object> history)
    {
        if (maximum <= 0 || hit.Target is not { } recipient || order.Count < 2)
            return (maximum, hit);
        var departures = hit.RecipientController?.Game?.DepartureCount;
        if (_future is null || departures != _departureCount)
        {
            _departureCount = departures;
            _future = IndexFuture();
        }
        if (!_future.TryGetValue(recipient, out var sameRecipient)
            || sameRecipient.After(Order) is not { } future)
            return (maximum, hit);

        var later = !SameSource(hit, future.First) ? future.First : future.Other;
        if (later is null) return (maximum, hit);
        // Earlier shields cannot act again on this hit (CR 614.5). Their unspent points
        // compete with the current shield for the same damage from later sources (CR 615.7).
        long pool = hit.AvailablePrevention(shield);
        foreach (var applied in history)
            if (applied is FiniteDamageShield previous && previous != shield && previous.Names(hit))
                pool += hit.AvailablePrevention(previous);
        var minimum = Math.Clamp(pool - future.Capacity, 0L, maximum);
        return ((int)minimum, later);
    }

    private Dictionary<object, FutureHits> IndexFuture()
    {
        var byRecipient = new Dictionary<object, FutureHits>(ReferenceEqualityComparer.Instance);
        for (var index = order.Count - 1; index > Order; index--)
        {
            var hit = order[index];
            if (hit.CantBePrevented || hit.Source is null || !Includes(hit.Index) || !hit.CanStillBeDealt
                || DamageFunnel.IntentFor(hit.Recipient, hit.Amount, hit.Source, combat, hit.Info) is not { } intent
                || replacements.CantBePrevented(intent))
                continue;

            if (!byRecipient.TryGetValue(hit.Recipient, out var sameRecipient))
                byRecipient.Add(hit.Recipient, sameRecipient = new FutureHits());
            sameRecipient.Add(index, intent);
        }
        return byRecipient;
    }

    private static bool SameSource(DamageIntent first, DamageIntent second) =>
        ReferenceEquals(first.Source, second.Source) && first.SourceInfo?.Object == second.SourceInfo?.Object;

    private sealed class FutureHits
    {
        private readonly List<Future> _reverse = [];

        internal void Add(int order, DamageIntent intent)
        {
            if (_reverse.Count == 0)
                _reverse.Add(new(order, intent.Amount, intent, null));
            else
            {
                var later = _reverse[^1];
                _reverse.Add(new(order, later.Capacity + intent.Amount, intent,
                    SameSource(later.First, intent) ? later.Other : later.First));
            }
        }

        internal Future? After(int order)
        {
            while (_reverse.Count > 0 && _reverse[^1].Order <= order)
                _reverse.RemoveAt(_reverse.Count - 1);
            return _reverse.Count == 0 ? null : _reverse[^1];
        }
    }

    private readonly record struct Future(int Order, long Capacity, DamageIntent First, DamageIntent? Other);
}
