using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Counters;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

public partial class TriggerManager
{
    private List<TriggeredAbility>? _watchedDamage;
    private Dictionary<object, List<TriggeredAbility>>? _watchedSelfDamage;
    private int _watchedPlayerHits;
    private int _watchedPlayerPoison;
    private int _watchedSacrifice;
    internal bool HasWatchedSacrifice => _watchedSacrifice != 0;
    internal bool HasWatchedPlayerHits => _watchedPlayerHits != 0;
    internal bool HasWatchedPlayerPoison => _watchedPlayerPoison != 0;
    internal bool HasWatchedDamage => _watchedDamage is { Count: > 0 } || _watchedSelfDamage is { Count: > 0 };

    private void AddDamageWatch(TriggeredAbility ability)
    {
        CountDamageWatch(ability, 1);
        if (ability.Definition?.When is not TriggerDef.WatchedDamage { By.Kind: DamageSubjectKind.Self })
        {
            (_watchedDamage ??= []).Add(ability);
            return;
        }

        var bySource = _watchedSelfDamage ??= new(ReferenceEqualityComparer.Instance);
        if (!bySource.TryGetValue(ability.Source, out var own)) bySource.Add(ability.Source, own = []);
        own.Add(ability);
    }

    private void RemoveDamageWatch(TriggeredAbility ability)
    {
        CountDamageWatch(ability, -1);
        if (_watchedSelfDamage?.TryGetValue(ability.Source, out var own) == true && own.Remove(ability))
        {
            if (own.Count == 0) _watchedSelfDamage.Remove(ability.Source);
        }
        else _watchedDamage?.Remove(ability);
    }

    private void CountDamageWatch(TriggeredAbility ability, int change)
    {
        if (ability.Definition is not { When: TriggerDef.WatchedDamage rule } frame) return;
        if (frame is { Optional: false, Effect: EffectDef.PlayerSacrifices { Who: Drawers.TriggeringPlayer } })
            _watchedSacrifice += change;
        if (rule is not { To.Kind: DamageSubjectKind.Player, Kind: not DealtDamage.Noncombat }) return;
        _watchedPlayerHits += change;
        if (frame.Effect is EffectDef.PutCounters { Who: Affected.TriggeringPlayer, Counter: var counter }
            && counter == CounterType.Poison)
            _watchedPlayerPoison += change;
    }

    // CR 603.2: a self watch can match only its source. An unrelated source never visits its list.
    internal DamageWatches DamageWatchesOf(object? dealer) =>
        new(_watchedDamage, dealer is null ? null : _watchedSelfDamage?.GetValueOrDefault(dealer));

    internal readonly struct DamageWatches(List<TriggeredAbility>? general, List<TriggeredAbility>? own)
    {
        public Enumerator GetEnumerator() => new(general, own);

        internal struct Enumerator(List<TriggeredAbility>? general, List<TriggeredAbility>? own)
        {
            private int _index = -1;

            public TriggeredAbility Current => _index < (general?.Count ?? 0)
                ? general![_index] : own![_index - (general?.Count ?? 0)];

            public bool MoveNext() => ++_index < (general?.Count ?? 0) + (own?.Count ?? 0);
        }
    }

    internal WatchedDamageBatch.Packet? CaptureDamage(ref WatchedDamageBatch? batch, in WatchedDamageHit hit)
    {
        WatchedDamageBatch.Packet? packet = null;
        WatchedSubjectMatches dealers = default;
        WatchedSubjectMatches recipients = default;
        foreach (var watcher in DamageWatchesOf(hit.Dealer))
        {
            if (watcher.Definition?.When is not TriggerDef.WatchedDamage rule
                || watcher.ControllerNow() is not { HasLost: false } you
                || !rule.Matches(hit, watcher.Source as Permanent, you, ref dealers, ref recipients))
                continue;

            var by = rule.Frequency is DamageFrequency.Dealer or DamageFrequency.Pair
                ? WatchedDamageBatch.End.Of(hit.Dealer, hit.DealerObject) : default;
            var to = rule.Frequency is DamageFrequency.Recipient or DamageFrequency.Pair
                ? WatchedDamageBatch.End.Of(hit.Recipient, hit.RecipientObject) : default;
            var key = new WatchedDamageBatch.Key(watcher, by, to);
            if (batch?.Receipts.TryGetValue(key, out var previous) == true)
            {
                batch.Receipts[key] = previous with { Amount = previous.Amount + hit.Amount };
                continue;
            }

            var named = rule.NamedPermanent;
            var namesRecipient = rule.NamesRecipient;
            var card = named is null ? null : (namesRecipient ? hit.Recipient : hit.Dealer) as Card;
            var player = rule.NamesPlayer ? hit.Recipient as Player : rule.NamesDealerController ? hit.Info?.Controller : null;
            var source = rule.NamesDealerController && hit.Dealer is Card dealer && hit.DealerObject is { } instance
                ? new TriggeringObject(dealer, instance) : null;
            var occurrence = new WatchedDamageOccurrence(card,
                namesRecipient ? hit.RecipientObject : hit.DealerObject, player, source);
            if (Match(watcher, occurrence, null) is { } match)
                (batch ??= new()).Receipts.Add(key, new(this, match, hit.Amount, rule.Minimum, packet ??= new()));
        }
        return packet;
    }

    internal static void PublishDamageAmount(WatchedDamageBatch? batch)
    {
        if (batch is null) return;
        foreach (var (_, receipt) in batch.Receipts)
        {
            if (receipt.Amount < receipt.Minimum || receipt.Match.Source.Controller is not { HasLost: false }) continue;
            receipt.Manager.PublishMatch(receipt.Match with
            {
                Event = receipt.First.Event ?? receipt.Match.Event,
                Values = receipt.Match.Values with { Amount = receipt.Amount },
            });
        }
    }
}
