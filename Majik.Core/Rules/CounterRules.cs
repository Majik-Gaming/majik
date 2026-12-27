using Majik.Core.Abilities;
using Majik.Core.Spells;
using Majik.Core.Stack;

namespace Majik.Core.Rules;

/// <summary>The one answer to "can this be countered now?" (CR 101.2, 701.6a), for the counter primitive, target
/// offering and the bots.</summary>
public static class CounterRules
{
    /// <summary>False for a spell or ability protected from counters (CR 101.2). The stack entry stays a legal target.</summary>
    public static bool CanBeCountered(IStackObject o) => StackEntry.Unwrap(o) switch
    {
        Spell card => !card.CannotBeCountered && !CastingRestrictions.CannotBeCounteredThisTurn(card)
            && !SpellsCannotBeCounteredAbility.Protects(card),
        ISpell spell => !spell.CannotBeCountered,
        IStackObject ability when ability is IActivatedAbility or ITriggeredAbility =>
            !SpellsCannotBeCounteredAbility.Protects(o),
        _ => true,
    };
}
