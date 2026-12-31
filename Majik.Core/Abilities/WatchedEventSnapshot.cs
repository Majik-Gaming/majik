using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>Immutable event operands. A fork supplies its own object, seat and attack references (CR 400.7, 603.2).</summary>
internal abstract record WatchedEventSnapshot(TriggeringObject Subject, Player? SubjectController, Player? OtherSide, int? Amount)
{
    internal virtual TriggeringAttack? DeclaredAttack => null;
    internal abstract WatchedEventSnapshot Rebind(TriggeringObject subject, Func<Player?, Player?> seat, TriggeringAttack? attack);
}

internal sealed record DeclaredAttackSnapshot(TriggeringObject Attacker, Player? AttackerController, TriggeringAttack Attack)
    : WatchedEventSnapshot(Attacker, AttackerController, Attack.DefendingPlayer, null)
{
    internal override TriggeringAttack DeclaredAttack => Attack;

    internal override WatchedEventSnapshot Rebind(TriggeringObject subject, Func<Player?, Player?> seat, TriggeringAttack? attack) =>
        new DeclaredAttackSnapshot(subject, seat(AttackerController), attack!);
}
