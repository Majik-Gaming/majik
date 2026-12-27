using Majik.Core.Abilities;
using Majik.Core.Spells;
using Majik.Core.Stack;

namespace Majik.Core.Targeting;

[Flags]
internal enum StackObjectKind
{
    None = 0,
    Spell = 1,
    Activated = 2,
    Triggered = 4,
    Ability = Activated | Triggered,
    Any = Spell | Ability,
}

/// <summary>A target on the stack (CR 115.1a): one spell or one occurrence of an activated or triggered ability.
/// Mana abilities don't use the stack (CR 605.3b, 605.4a).</summary>
internal sealed record StackObjectSelector(StackObjectKind Kinds) : Selector
{
    public override IReadOnlyList<object> Select(SelectorView view) =>
        [.. view.Game.Stack.TargetableOnStack().Where(entry => Matches(entry, Kinds))];

    internal static bool Matches(object candidate, StackObjectKind kinds)
    {
        var kind = StackEntry.Unwrap(candidate) switch
        {
            IManaAbility or TriggeredManaAbility => StackObjectKind.None,
            ISpell => StackObjectKind.Spell,
            IActivatedAbility => StackObjectKind.Activated,
            ITriggeredAbility => StackObjectKind.Triggered,
            _ => StackObjectKind.None,
        };
        return (kinds & kind) != 0;
    }
}
