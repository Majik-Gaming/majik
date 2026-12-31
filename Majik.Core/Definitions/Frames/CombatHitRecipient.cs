using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

/// <summary>The printed recipient of a combat hit (CR 109.5, 510.2).</summary>
public enum CombatHitRecipient
{
    Player,
    OneOfYourOpponents,
    EnchantedPlayer,
    DefendingPlayer,
    PlayerOrBattle,
}

internal static class CombatHitRecipientRules
{
    internal static bool NamesPlayer(this CombatHitRecipient recipient) => recipient != CombatHitRecipient.PlayerOrBattle;

    internal static bool Matches(this CombatHitRecipient recipient, TriggerPlayer to, Player you,
        Permanent? watcher, Player? player, Permanent? permanent) => player is not null
        ? Triggers.IsDamagedSeat(to, you, player)
            && (recipient != CombatHitRecipient.EnchantedPlayer || ReferenceEquals(watcher?.Enchanted, player))
        : recipient == CombatHitRecipient.PlayerOrBattle && permanent is { IsBattle: true };
}
