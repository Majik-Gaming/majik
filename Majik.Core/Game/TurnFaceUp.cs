using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Game;

/// <summary>
/// Rules 116.2b, 701.40b, 702.37e, 708.7. A player who controls a face-down permanent may turn it face up
/// any time they have priority, by paying the cost for it. It is a special action: it uses no stack, no
/// player can respond to it, and the permanent is face up at once (<see cref="PermanentTurnedFaceUp"/> then
/// tells the abilities that trigger on it, CR 708.8). It is no ability of the permanent, so it is neither
/// activated nor countered, and an effect that removes the permanent's abilities does not take it away.
/// The one query that offers it also rechecks it when it is taken, as <see cref="RoomDoor"/> does.
/// </summary>
/// <param name="Permanent">The face-down permanent.</param>
/// <param name="Object">The object that was offered: an offer for an object that has since changed (it left,
/// or someone else controls it) is stale and spends nothing.</param>
/// <param name="Cost">The mana cost to pay, as printed, braces and all.</param>
internal sealed record TurnFaceUp(Permanent Permanent, ObjectRef Object, string Cost)
{
    // What the cost is for is not said: a player the object is hidden from may read the prompt (CR 708.2).
    // CR 116.2b, 605.3a: keep the permanent available to turn face up while making mana.
    private TotalCost Total => TotalCost.OfMana(ManaCost.Parse(Cost), ManaSpendContext.None.Taking([Permanent]),
        what: "turning it face up");

    /// <summary>The ways <paramref name="permanent"/>'s controller, <see cref="GameContext.Self"/>, may turn
    /// it face up now and can pay for. Priority is the only timing (CR 116.2b): the sorcery window is not asked,
    /// so this is also offered on an opponent's turn and with a spell on the stack.</summary>
    internal static IEnumerable<TurnFaceUp> Offered(Permanent permanent, GameContext game, ManaAvailability mana)
    {
        if (permanent.Zone != ZoneType.Battlefield || !permanent.IsFaceDown
            || (permanent.Controller ?? permanent.Owner) != game.Self) yield break;
        // Manifest, manifest dread and cloak: the creature card it is, for its mana cost.
        if (permanent is not ManifestedCreature { TurnUpManaCost: { } cost }) yield break;
        var route = new TurnFaceUp(permanent, permanent.Ref, cost);
        if (Payment.IsPayable(route.Total, PaymentContext.For(game.Self), mana, permanent)) yield return route;
    }

    /// <summary>The offer for <paramref name="permanent"/> as it stands now, or null when it no longer holds.
    /// <paramref name="cost"/> names the way when a permanent has more than one; null: the only one.</summary>
    internal static TurnFaceUp? Current(Permanent permanent, string? cost, GameContext game)
    {
        var offers = Offered(permanent, game, new ManaAvailability(PaymentContext.For(game.Self)))
            .Where(t => cost is null || t.Cost == cost).Take(2).ToList();
        return offers.Count == 1 ? offers[0] : null;
    }

    /// <summary>Rechecks the offer, pays and turns the permanent face up (CR 116.2b, 708.8).
    /// A refusal tells the acting seat why the special action did not happen.</summary>
    internal static async Task<bool> TakeAsync(PriorityAction.TurnFaceUp choice, GameContext game, IPlayerAgent agent,
        CancellationToken ct)
    {
        const string unavailable = "That turn face up option is no longer available.";
        if (Current(choice.Permanent, choice.Cost, game) is not { } offer)
        {
            agent.NotifyActionReversed(unavailable);
            return false;
        }

        using var libraryTopSight = game.Self.Game?.BeginLibraryTopProposal() ?? default;
        var payer = PaymentContext.For(game.Self);
        var receipt = await Payment.PayAsync(offer.Total, payer, offer.Permanent, AgentDecisions.Of(agent), game, ct)
            .ConfigureAwait(false);
        if (receipt is null) return false; // The player cancelled the payment.
        if (!receipt.Paid)
        {
            agent.NotifyActionReversed(receipt.Failure ?? "The cost to turn face up could not be paid.");
            return false;
        }

        if (offer.Permanent.Ref == offer.Object && offer.Permanent is ManifestedCreature manifested
            && manifested.TryTurnFaceUp(libraryTopSight) is not null) return true;

        agent.NotifyActionReversed(unavailable);
        return false;
    }
}
