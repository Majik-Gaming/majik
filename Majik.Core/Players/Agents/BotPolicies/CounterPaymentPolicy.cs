using Majik.Core.Rules;
using Majik.Core.Spells;
using Majik.Core.Stack;

namespace Majik.Core.Players.Agents.BotPolicies;

internal static class CounterPaymentPolicy
{
    // CR 101.2, 701.6a: there is nothing to buy if the spell can already survive the counter.
    // Count the actual spell's X and give a card two points beside its spent mana.
    internal static bool KeepsFromCounter(IStackObject target, int mana) =>
        CounterRules.CanBeCountered(target)
        && mana <= (StackEntry.Unwrap(target) is ISpell spell ? (long)SpellManaValue.Of(spell) : 0) + 2;
}
