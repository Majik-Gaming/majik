using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Payments;

namespace Majik.Core.Players.Agents;

/// <summary>
/// CR 601.2g — which mana abilities a bot is willing to activate for a cast.
/// One policy for every place that decides it: the bot's choice of sources
/// (<c>BotPlayerAgent</c>) and the answer it gives to what pays part of a
/// spell's total cost (<see cref="TotalCostPayments"/>, #5985), so the objects
/// it taps for convoke or improvise are the ones its mana does not need.
/// </summary>
public static class BotManaPolicy
{
    /// <summary>
    /// What a bot activates to pay a cost: nothing that sacrifices or discards,
    /// except a source made to be spent (<see cref="MadeToBeSpent"/>). The one
    /// judge for both ends: the offer to a bot seat counts only these
    /// (<see cref="Player.DeclinesToActivate"/>), so it proposes no cast or
    /// activation it would cancel at the mana prompt.
    /// </summary>
    public static bool WillActivate(IManaAbility ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return !ability.CostSacrificesOrDiscards || MadeToBeSpent(ability);
    }

    /// <summary>
    /// A source a bot spends for mana: its cost sacrifices only itself and it
    /// is a token or neither a creature nor a land (a Treasure, an Eldrazi Spawn
    /// or Scion, Lotus Bloom, Chromatic Sphere). A creature card or a land that
    /// sacrifices itself (Wild Cantor, Crystal Vein) or a cost that sacrifices
    /// another permanent (Phyrexian Tower) is never chosen this way.
    /// </summary>
    public static bool MadeToBeSpent(IManaAbility ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return ability.CostSacrificesOnlyItsSource
            && ability.Source is Permanent source
            && (source.IsToken
                || !source.IsEffectivelyCreature() && !CurrentCharacteristics.HasType(source, Cards.Types.CardType.Land));
    }

    /// <summary>Keep a payable choice or use the engine's free proposal. When the cost needs a consumable source,
    /// name the sources chosen by the ordinary payment search (CR 601.2g, 605.3a).</summary>
    public static PaymentAnswer CompletePayment(PaymentRequest request, PaymentAnswer preferred)
    {
        if (request.Check(preferred) is null) return preferred;
        if (request.Proposal is not null) return PaymentAnswer.Proposed;
        var payable = request.Context.Search.SelectSourcesAllowing(request.Context.Payer, request.Cost.Match,
            MadeToBeSpent, request.Context.Exclude, request.Cost.Spend);
        return payable is null ? PaymentAnswer.Cancelled : request.OrBackOut(request.AnswerFrom(payable));
    }

    /// <summary>A list picked in battlefield order can name a sacrifice while another land could pay.
    /// Use the payment search for these lists, preferring a payment that keeps the sources (CR 601.2g, 605.3a).</summary>
    internal static PaymentAnswer EnginePayment(PaymentRequest request, List<ICard>? sources)
    {
        if (sources is not { Count: > 0 }) return CompletePayment(request, PaymentAnswer.Proposed);
        foreach (var source in sources)
        {
            if (source is not Permanent permanent || (!permanent.IsToken && !MaySacrificeItself(permanent))) continue;
            var fewest = CompletePayment(request, PaymentAnswer.Proposed);
            return fewest.IsCancelled ? request.OrBackOut(request.AnswerFrom(sources)) : fewest;
        }
        return CompletePayment(request, request.AnswerFrom(sources));
    }

    private static bool MaySacrificeItself(Permanent source)
    {
        if (!source.MayHaveAbility(static ability => ability is IManaAbility { CostSacrificesOnlyItsSource: true })) return false;
        var abilities = source.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is IManaAbility { CostSacrificesOnlyItsSource: true }) return true;
        return false;
    }

    /// <summary>
    /// An ability that takes no other object: it sacrifices, discards, exiles
    /// or taps nothing but its own source. What a bot's mana can pay without
    /// costing it another permanent or card, the first thing it asks about
    /// when it chooses what to tap for convoke or improvise.
    /// </summary>
    public static bool TakesNoOtherObject(IManaAbility ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return !ability.CostSacrificesOrDiscards
            && !ManaPaymentState.IsOpaque(ability)
            && ability.ExtraCost?.Component is not ITapChoiceCost
            && ManaPaymentState.CardChoiceOf(ability, ability.Controller) is null;
    }

    /// <summary>
    /// What a bot may count on once the first question finds nothing: also a
    /// tap of another permanent (Springleaf Drum) and a source made to be
    /// spent (<see cref="MadeToBeSpent"/>). Never a sacrifice of a creature to
    /// another permanent's ability (Phyrexian Altar).
    /// </summary>
    public static bool MayTapOrSpend(IManaAbility ability)
    {
        ArgumentNullException.ThrowIfNull(ability);
        return TakesNoOtherObject(ability) || MadeToBeSpent(ability)
            || (ability.ExtraCost?.Component is ITapChoiceCost && !ability.CostSacrificesOrDiscards);
    }
}
