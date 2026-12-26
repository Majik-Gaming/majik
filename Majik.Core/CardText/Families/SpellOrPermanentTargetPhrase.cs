using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The printed alternatives of one stack-or-battlefield slot (CR 115.1).</summary>
internal static class SpellOrPermanentTargetPhrase
{
    private static readonly (string Words, SpellOrPermanentSelector Selector)[] Forms =
    [
        ("target spell or creature", new(ObjectFilter.Any, ObjectFilter.Is(CardType.Creature))),
        ("target spell or permanent", new(ObjectFilter.Any, ObjectFilter.Any)),
        ("target spell or permanent with mana value 1 or greater",
            new(ObjectFilter.SpellManaValueAtLeast(1), ObjectFilter.PermanentManaValueAtLeast(1))),
        ("target spell or nonland permanent an opponent controls",
            new(ObjectFilter.AnOpponentControls, !ObjectFilter.Is(CardType.Land) & ObjectFilter.AnOpponentControls)),
    ];

    internal static TargetSpec? Read(string words)
    {
        foreach (var (printed, selector) in Forms)
            if (words == printed) return new TargetSpec(selector, 1, 1, TargetRules.None) { Description = printed };
        return null;
    }

    internal static string? Print(TargetSpec target)
    {
        if (target is not { Min: 1, Max: 1, Filter: SpellOrPermanentSelector selector } || target.Rules != TargetRules.None)
            return null;
        foreach (var (printed, form) in Forms)
            if (selector == form) return printed;
        return null;
    }

    internal static TargetSpec Describe(TargetSpec target) => target with
    {
        Description = Print(target) ?? throw new InvalidOperationException("The target does not have a spell-or-permanent wording."),
    };
}
