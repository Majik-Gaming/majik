using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.Targeting;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>
/// CR 601.2c, 602.2b, 603.3d, 115.7. Objects and players became targets of a spell or
/// ability. <see cref="OntoTheStack"/> matches at target choice and publishes the event
/// once the announcement is committed. For copies and changed targets both happen together.
/// </summary>
public class TargetsChosenEvent : GameEvent
{
    /// <summary>
    /// The stack object (spell or ability) that has targets.
    /// </summary>
    public IStackObject StackObject => _stackObject ?? throw new InvalidOperationException("The targeting announcement is provisional.");

    private IStackObject? _stackObject;

    // These values are available at target choice, before the proposal has its stack entry.
    internal Player TargetingController { get; }
    internal ICard? TargetingSpell { get; }
    internal TriggerManager? MatchedBy { get; set; }
    internal List<TriggerMatch>? Matches { get; set; }

    /// <summary>
    /// The targets that were chosen.
    /// </summary>
    public IReadOnlyList<ITarget> Targets { get; }

    // A repeated activation can share its ability object with an earlier stack entry.
    internal IStackObject? TargetingEntry { get; private set; }

    internal TargetsChosenEvent(IStackObject stackObject, IEnumerable<ITarget> targets, Guid? entryId = null)
        : this((stackObject ?? throw new ArgumentNullException(nameof(stackObject))).Controller,
            (stackObject as ISpell)?.Card, targets) =>
        Commit(stackObject, entryId);

    internal TargetsChosenEvent(Player controller, ICard? spell, IEnumerable<ITarget> targets)
    {
        TargetingController = controller;
        TargetingSpell = spell;
        Targets = targets?.ToList().AsReadOnly() ?? throw new ArgumentNullException(nameof(targets));
    }

    internal void Commit(IStackObject stackObject, Guid? entryId)
    {
        _stackObject = stackObject;
        TargetingEntry = entryId is { } id && stackObject is not ISpell
            ? new StackEntry(stackObject, id) : stackObject;
    }
}
