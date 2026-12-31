using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

public partial class TriggerManager
{
    private List<TriggeredAbility>? _watchedDamage;
    internal bool HasWatchedDamage => _watchedDamage is { Count: > 0 };
    internal IReadOnlyList<TriggeredAbility> WatchedDamage =>
        (IReadOnlyList<TriggeredAbility>?)_watchedDamage ?? Array.Empty<TriggeredAbility>();

    internal void CaptureDamage(ref WatchedDamageBatch? batch, in WatchedDamageHit hit)
    {
        if (_watchedDamage is not { Count: > 0 } watchers) return;
        WatchedSubjectMatches dealers = default;
        WatchedSubjectMatches recipients = default;
        foreach (var watcher in watchers)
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
            var namesRecipient = named is not null && (rule.Receiving || rule.Frequency == DamageFrequency.Recipient);
            var card = named is null ? null : (namesRecipient ? hit.Recipient : hit.Dealer) as Card;
            var player = rule.NamesPlayer ? hit.Recipient as Player : rule.NamesDealerController ? hit.Info?.Controller : null;
            var occurrence = new WatchedDamageOccurrence(card,
                namesRecipient ? hit.RecipientObject : hit.DealerObject, player);
            if (Match(watcher, occurrence, null) is { } match)
                (batch ??= new()).Receipts.Add(key, new(this, match, hit.Amount, rule.Minimum));
        }
    }

    internal static void PublishDamageAmount(WatchedDamageBatch? batch)
    {
        if (batch is null) return;
        foreach (var (_, receipt) in batch.Receipts)
        {
            if (receipt.Amount < receipt.Minimum || receipt.Match.Source.Controller is not { HasLost: false }) continue;
            receipt.Manager.PublishMatch(receipt.Match with
            {
                Values = receipt.Match.Values with { Amount = receipt.Amount },
            });
        }
    }
}
