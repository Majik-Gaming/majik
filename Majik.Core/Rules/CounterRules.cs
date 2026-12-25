using Majik.Core.Spells;
using Majik.Core.Stack;

namespace Majik.Core.Rules;

/// <summary>The one answer to "can this be countered now?" (CR 101.2, 701.6a), for the counter primitive, target
/// offering and the bots.</summary>
public static class CounterRules
{
    /// <summary>False for a spell that can't be countered, by its own stamp, by an effect that lasts this turn or by a
    /// permanent's static ability (<see cref="SpellsCannotBeCounteredAbility"/>).
    /// Abilities and every other stack object can be countered by what counters them.</summary>
    public static bool CanBeCountered(IStackObject o) =>
        o is not ISpell spell
        || !spell.CannotBeCountered
        && !(o is Spell card && (CastingRestrictions.CannotBeCounteredThisTurn(card) || SpellsCannotBeCounteredAbility.Protects(card)));
}
