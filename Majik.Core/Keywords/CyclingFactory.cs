using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 702.29a, CR 702.29c, CR 702.29d. Plain cycling pays its price and discards its own card from the hand.
/// The tagged discard publishes the cycle event during payment, even if the activation is later countered.
/// </summary>
public static class CyclingFactory
{
    /// <summary>Attach the cycling marker and activation to a card whose owner has been assigned.</summary>
    /// <param name="source">The card that has cycling.</param>
    /// <param name="cycleCost">The printed price. The factory adds the self-discard cost.</param>
    /// <param name="eventBus">Optional bus for a cost paid outside the game payment pipeline.</param>
    public static ActivatedAbility Build(ICard source, ICost cycleCost, IEventBus? eventBus = null)
    {
        var ability = CreateAbility(source, cycleCost, label: null, eventBus);
        source.AddAbility(new KeywordAbility(ZoneKeywords.Cycling, source, ability.Controller));
        source.AddAbility(ability);
        return ability;
    }

    /// <summary>Attach the cycling activation. The calling binder supplies the keyword marker.</summary>
    public static ActivatedAbility AddAbility(ICard source, ICost cycleCost, string? label = null, IEventBus? eventBus = null)
    {
        var ability = CreateAbility(source, cycleCost, label, eventBus);
        source.AddAbility(ability);
        return ability;
    }

    private static readonly EffectDef.Draw DrawOne = new(QuantityDef.Of(1));

    /// <summary>Materialize the activation for a legacy binder or a definition's printed face.</summary>
    internal static ActivatedAbility CreateAbility(
        ICard source, ICost cycleCost, string? label, IEventBus? eventBus = null, CyclingDef? definition = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(cycleCost);
        var owner = source.Owner
            ?? throw new ArgumentException("A cycling ability draws for the card's owner: set the owner first.", nameof(source));

        return new ActivatedAbility(
            source: source,
            controller: owner,
            costs: [cycleCost, new DiscardSelfCost(source, cycling: true, cyclingBus: eventBus)],
            effects: [new ActivatedAbilityDef.BoundEffect(DrawOne, source, $"{source.Name}: cycling — draw a card")],
            rebindSafe: true)
        {
            Label = label,
            KeywordName = ZoneKeywords.Cycling,
            ActivatedFrom = ZoneType.Hand,
            Definition = definition,
        };
    }
}
