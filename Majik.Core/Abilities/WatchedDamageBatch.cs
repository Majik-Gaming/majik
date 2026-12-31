using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>One positive post-replacement packet. Card incarnations and spell copies have distinct identities (CR 400.7, 707.10).</summary>
internal readonly record struct WatchedDamageHit(object Recipient, ObjectRef? RecipientObject,
    object? Dealer, ObjectRef? DealerObject, DamageSourceInfo? Info, int Amount, bool Combat)
{
    internal static WatchedDamageHit Of(object recipient, object? dealer, DamageSourceInfo? info, int amount, bool combat)
    {
        var identity = dealer is Card card && DamageSourceScope.Current is Spells.Spell spell && ReferenceEquals(spell.Card, card)
            ? DamageSourceChoice.SpellObject(card, spell) : info?.Object ?? (dealer as Card)?.Ref;
        return new(recipient, (recipient as Card)?.Ref, dealer, identity, info, amount, combat);
    }
}

internal sealed class WatchedDamageOccurrence(Card? named, ObjectRef? namedObject, Player? player) : GameEvent
{
    internal Card? Named { get; } = named;
    internal ObjectRef? NamedObject { get; } = namedObject;
    internal Player? Player { get; } = player;
}

/// <summary>Keep the first firing snapshot and fold only packets the ability actually watched (CR 120.9, 603.2c).</summary>
internal sealed class WatchedDamageBatch
{
    internal readonly record struct End(object? Identity, ObjectRef? Object)
    {
        internal static End Of(object? identity, ObjectRef? reference) =>
            reference is not null ? new(null, reference) : new(identity, null);
    }

    internal readonly record struct Key(ITriggeredAbility Ability, End Dealer, End Recipient);
    internal readonly record struct Receipt(TriggerManager Manager, TriggerMatch Match, int Amount, int Minimum);
    internal OrderedDictionary<Key, Receipt> Receipts { get; } = [];
}
