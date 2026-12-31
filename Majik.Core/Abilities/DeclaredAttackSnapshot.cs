using Majik.Core.Players;

namespace Majik.Core.Abilities;

internal sealed record DeclaredAttackSnapshot(TriggeringObject Attacker, Player? AttackerController, TriggeringAttack Attack)
    : WatchedEventSnapshot(Attacker, AttackerController, Attack.DefendingPlayer, null)
{
    internal override TriggeringAttack DeclaredAttack => Attack;

    internal override WatchedEventSnapshot Rebind(TriggeringObject subject, Func<Player?, Player?> seat, TriggeringAttack? attack) =>
        new DeclaredAttackSnapshot(subject, seat(AttackerController), attack!);
}
