using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;

namespace Majik.Core.Domain.DomainEvents;

internal interface ICombatBlockEvent;

/// <summary>CR 508.3a, 509.3a — the two declarations "attacks or blocks" triggers on.</summary>
internal interface IAttackOrBlockDeclaration;

/// <summary>CR 509.3c — an effect changed this attacker from unblocked to blocked.</summary>
internal sealed class AttackerBecameBlockedEvent(ObjectRef attacker) : GameEvent, ICombatBlockEvent
{
    internal ObjectRef Attacker { get; } = attacker;
}

/// <summary>
/// CR 509.1 — blockers were declared: one event for the whole declaration,
/// after each blocker's <see cref="CreatureBlocksEvent"/>, also when no
/// creature blocks. It is what "whenever ~ becomes blocked" triggers on
/// (CR 509.1h, 509.3c): ask <see cref="CombatState.IsBlocked"/>.
/// </summary>
public class BlockersDeclaredEvent : GameEvent, ICombatBlockEvent, IAttackOrBlockDeclaration
{
    /// <summary>The game's combat (<c>Game.Combat</c>), as it goes on.</summary>
    public CombatState Combat { get; }

    public BlockersDeclaredEvent(CombatState combat)
        : base()
    {
        Combat = combat ?? throw new ArgumentNullException(nameof(combat));
    }
}
