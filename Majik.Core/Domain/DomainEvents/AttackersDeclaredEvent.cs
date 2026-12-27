using Majik.Core.Abilities;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Players.Agents;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>
/// CR 508.1 — attackers were declared: one event for the whole declaration,
/// after each attacker's <see cref="CreatureAttacksEvent"/>. It is what
/// "whenever you attack" and "whenever you attack with ..." trigger on
/// (CR 508.1m, 508.3). A combat in which no creature was declared has none
/// (CR 508.8), and a creature put onto the battlefield attacking raises none
/// (CR 508.4).
/// </summary>
public class AttackersDeclaredEvent : GameEvent
{
    /// <summary>The game's combat (<c>Game.Combat</c>), as it goes on: read at
    /// resolution it answers for then, not for the declaration.</summary>
    public CombatState Combat { get; }

    /// <summary>Whether any declared attacker was goaded (CR 508.1m, 508.4, 701.15).</summary>
    internal bool HasGoadedAttacker { get; }

    // Most declarations need neither projection. Keep the same storage for games that use just one.
    private object? _captured;

    private sealed record Operands(IReadOnlyList<TriggeringObject> Objects, HashSet<Guid> Players);

    // Only declaration listeners that need the cohort (CR 603.4) capture it.
    internal IReadOnlyList<TriggeringObject> DeclaredObjects
    {
        get
        {
            if (_captured is Operands both) return both.Objects;
            if (_captured is IReadOnlyList<TriggeringObject> known) return known;
            var objects = Combat.DeclaredAttackerObjects();
            _captured = _captured is HashSet<Guid> players ? new Operands(objects, players) : objects;
            return objects;
        }
    }

    internal bool AttackedPlayer(Guid player)
    {
        if (_captured is Operands both) return both.Players.Contains(player);
        if (_captured is HashSet<Guid> known) return known.Contains(player);
        var players = Combat.DeclaredPlayerTargets();
        _captured = _captured is IReadOnlyList<TriggeringObject> objects ? new Operands(objects, players) : players;
        return players.Contains(player);
    }

    public AttackersDeclaredEvent(CombatState combat) : this(combat, declared: null) { }

    internal AttackersDeclaredEvent(CombatState combat, IReadOnlyList<AttackerDeclaration>? declared)
    {
        Combat = combat ?? throw new ArgumentNullException(nameof(combat));
        HasGoadedAttacker = combat.Game.HasGoadedAttacker(combat, declared);
    }
}
