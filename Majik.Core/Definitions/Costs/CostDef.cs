using Majik.Core.Costs;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

/// <summary>
/// One cost of an ability, as the printed words say it: each
/// comma-separated part of a cost is a node (CR 602.1, 118). For a cost the rule
/// fixes the zone (you sacrifice permanents you control, CR 701.21a; you discard
/// from your hand), so a cost filters with an <see cref="Targeting.ObjectFilter"/>
/// and never a selector.
/// </summary>
public abstract partial record CostDef : IDefinitionData
{
    private protected CostDef() { }

    /// <summary>The cost the engine pays for this node, bound to the ability's source.</summary>
    internal abstract ICost Bind(CostContext context);

    /// <summary>Whether this cost can be offered during resolution (CR 118.12). An accepted price with no mana
    /// amount is bound to the payer when the ability resolves.</summary>
    internal virtual (bool Supported, ManaCost? Mana) ResolutionPrice() => default;

    /// <summary>CR 702.24a. Whether one age counter's price can be multiplied and bound as one payment.</summary>
    internal virtual bool CanRepeatForUpkeep => false;

    internal virtual (ManaCost? Mana, ICost? Other) BindRepeatedUpkeep(CostContext context, int count) =>
        throw new NotSupportedException("This cost cannot be repeated for cumulative upkeep.");

    internal virtual string? ResolutionManaWords(int targetSlot) => null;

    internal virtual ManaCost? ForecastResolutionMana(Players.Player caster, Cards.ICard casting, Spells.ISpell target, int? announcedX) =>
        ResolutionPrice().Mana;

    /// <summary>The additional cost a cast pays for this part of a printed price (CR 118.8, 601.2h).</summary>
    internal virtual IAdditionalCost AsAdditionalCost() =>
        throw new NotSupportedException($"{GetType().Name} is no part of a supported cast cost (CR 118.8).");

    /// <summary>The required cast clause for this part, or null when its words have no reader.</summary>
    internal virtual string? RequiredCastWords() => null;

    // A legacy binder may still read what its concrete cost paid.
    internal virtual IAdditionalCost BindLegacyAdditionalCost(Events.IEventBus? bus) => AsAdditionalCost();

    /// <summary>What paying this takes from a bot for good, in <see cref="Players.Agents.SacrificeTradePolicy.Value"/> points.
    /// Zero for mana and tapping, and for a sacrifice of a choice, which is valued on the board by its eligible permanents.</summary>
    internal virtual int PointsGivenUp(Cards.Permanent source) => 0;

    /// <summary>Whether a bot would rather keep what this takes than have what the activation buys.</summary>
    internal virtual bool BotKeeps(Players.Agents.BotCostQuestion question) => false;

    /// <summary>Whether the bot would pay this price to keep a permanent that just entered (CR 118.12a).</summary>
    internal virtual bool ShouldPayToKeep(Cards.Permanent entrant, Players.Player payer) => true;

    /// <summary>A price of a player's own resource as a mana ability's line prints it, and as builder source writes
    /// it; null for every other cost.</summary>
    internal virtual (string Words, string Source)? ResourcePrice() => null;

    /// <summary>The resources given up for an optional cast payment, or null when the bot should keep them.</summary>
    internal virtual int? OptionalPaymentPoints(Players.Player payer, int times) => 0;

    internal virtual int KickerPaymentPoints(Players.Player payer, int times) =>
        OptionalPaymentPoints(payer, times) ?? 3 * times;
}
