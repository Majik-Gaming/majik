using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 727.1 — what card abilities ask about the initiative. Each reads the game as it is when asked,
/// so an intervening "if" (CR 603.4) and a branch of a resolving ability (CR 608.2h) use the same
/// reader.
/// </summary>
internal static class InitiativeConditions
{
    /// <summary>"If you have the initiative".</summary>
    internal static bool Holds(Player player) => player.Game is { Initiative: { } holder } && holder == player;

    /// <summary>CR 508.5 — the defending player for <paramref name="attacker"/> has it: the player it
    /// attacks or the controller of the planeswalker it attacks.</summary>
    internal static bool DefendingPlayerHolds(Permanent attacker) =>
        CombatStatus.Of(attacker) is { Game.Initiative: { } holder } combat
        && combat.DefendingPlayerOf(attacker) == holder;

    /// <summary>"If you or a player you're attacking has the initiative". The player being attacked now,
    /// not a planeswalker's controller (CR 508.6), by a creature declared or put there (CR 508.4).</summary>
    internal static bool YouOrAPlayerYouAreAttackingHolds(Player you)
    {
        if (you.Game?.Initiative is not { } holder) return false;
        if (holder == you) return true;
        return CombatStatus.Of(you) is { } combat && combat.AttackingPlayer == you
            && combat.Attacks.Any(a => a.Target.IsPlayer && a.Target.DefendingPlayer == holder.Id);
    }
}

/// <summary>
/// CR 508.3, 508.6 — "whenever you attack the player who has the initiative": once for the
/// declaration of attackers, when a creature of the controller's is declared attacking that player.
/// </summary>
internal sealed class AttackTheInitiativeHolderCondition : ITriggerCondition
{
    public Type EventType => typeof(AttackersDeclaredEvent);

    public bool Matches(GameEvent e, ITriggeredAbility ability) =>
        e is AttackersDeclaredEvent declared
        && ability.Controller.Game?.Initiative is { } holder
        && declared.Combat.OpponentsAttackedBy(ability.Controller).Contains(holder.Id);
}
