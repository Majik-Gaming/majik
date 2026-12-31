using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>Immutable event operands. A fork supplies its own object, seat and attack references (CR 400.7, 603.2).</summary>
internal abstract record WatchedEventSnapshot(TriggeringObject Subject, Player? SubjectController, Player? OtherSide, int? Amount)
{
    internal virtual TriggeringAttack? DeclaredAttack => null;
    internal abstract WatchedEventSnapshot Rebind(TriggeringObject subject, Func<Player?, Player?> seat, TriggeringAttack? attack);
}
