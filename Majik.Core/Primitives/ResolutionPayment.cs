using Majik.Core.Decisions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Mana;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Core.Primitives;

/// <summary>
/// CR 118.3, 605.3a — the one way a player is asked to pay a cost while a
/// spell or ability resolves: "counter target spell unless its controller
/// pays {N}" (Mana Leak, Daze, ward), "pay {N}. If you don't, you lose the
/// game" (the Pacts), "sacrifice ... unless you pay" (echo, Stasis, Gateway
/// Plaza), "you may pay {N}. If you do" (Lightning Rift, Bloodthirsty
/// Adversary).
///
/// <para>
/// The payer may pay from their floating pool and by activating mana
/// abilities at that moment (CR 605.3a), through <see cref="Payment"/> as
/// every cost is: the offer counts any untapped source
/// (<see cref="Payment.IsPayable"/>, #3783), the mana prompt names the source
/// card, where an empty answer is auto-pay (which never sacrifices a source)
/// and Cancel is "not paid". The cost is neither a spell's nor an ability's, so
/// mana with a spend restriction does not pay it (CR 106.4); hybrid pips are
/// paid as the payer names them.
/// </para>
///
/// <para>
/// Flow: a payer who cannot pay is not asked (CR 118.3) and the caller applies
/// the consequence. Otherwise the payer's agent is asked
/// <see cref="IPlayerAgent.ChooseToPayAsync"/> (a person sees a Yes/No; the
/// bots answer on the merits). The payer activates the mana abilities, then chooses
/// the objects for the remaining costs in the live game (CR 605.3a, 601.2g-h).
/// Returns whether the cost was paid.
/// </para>
///
/// <para>
/// With no seat to ask (an effect executed directly by a unit test) the cost is
/// paid when the floating pool and the other parts can pay it, as before. With
/// a seat but no <see cref="ResolutionContext.Game"/> the seat is asked and the
/// mana is auto-paid (there is no game to show a mana prompt in).
/// </para>
/// </summary>
public static class ResolutionPayment
{
    /// <summary>
    /// Ask <paramref name="offer"/>'s payer to pay, and pay. True when paid.
    /// </summary>
    public static async ValueTask<bool> TryPayAsync(PaymentOffer offer, ResolutionContext ctx) =>
        await PayWithReceiptAsync(offer, ctx).ConfigureAwait(false) is { Paid: true };

    /// <summary>Pay while resolving and return the completed payment for instructions that refer
    /// to what paid it (CR 118.12, 608.2h). Null when no payment is attempted.</summary>
    public static ValueTask<PaymentReceipt?> PayWithReceiptAsync(PaymentOffer offer, ResolutionContext ctx) =>
        PayWithReceiptAsync(offer, ctx, accepted: false);

    private static async ValueTask<PaymentReceipt?> PayWithReceiptAsync(PaymentOffer offer, ResolutionContext ctx, bool accepted)
    {
        ArgumentNullException.ThrowIfNull(offer);
        ArgumentNullException.ThrowIfNull(ctx);
        if (offer.Payer is not { } payer || payer.HasLost) return null;

        // CR 107.3f: the cancellable tap picker chooses both whether to pay and how many.
        accepted |= offer.OtherCosts is [ITapChoiceCost { Requirement.IsAnyNumber: true }];
        var game = payer.Game;
        var multiplayer = game is { Players.Count: > 2 };
        while (!payer.HasLost)
        {
            try
            {
                return await AskAndPayAsync().ConfigureAwait(false);
            }
            catch (DecisionInterrupted interrupted) when (multiplayer)
            {
                if (interrupted.Intake is { } point)
                    await game!.DrainDeparturesAsync(point, ctx.Ct).ConfigureAwait(false);
                else
                    await game!.TakeUpConcessionsAsync(DepartureBoundary.ResolutionChoice, ctx.Ct).ConfigureAwait(false);
                if (game.NextInTurnOrder(payer) is null) return null;
            }
        }
        return null;

        async ValueTask<PaymentReceipt?> AskAndPayAsync()
        {
            var mana = offer.Mana ?? ManaCost.Zero;
            var subject = offer.Source ?? (offer.AtStake as ICard) ?? (offer.AtStake as Spells.ISpell)?.Card
                ?? ctx.SourceCard ?? ctx.Source;
            var context = PaymentContext.For(payer);
            // These parts can meet a choice between replacement effects (CR 616.1), which is awaited.
            if (offer.OtherCosts is [SacrificeFilteredCost { Resolving: true } or ReturnPermanentYouControlCost { Resolving: true }
                or MinusCounterOnCreatureAdditionalCost { Blights: true }])
                context = context with { Resolution = ctx };
            // CR 106.4 — neither a spell's cost nor an ability's: mana with a
            // spend restriction does not pay it.
            var cost = CostOf(payer, mana, offer.OtherCosts, subject?.Name, offer.Spend, subject);
            var decisions = ctx.DecisionsOf(payer);
            // No seat to ask: the historical posture (pay from the pool if able).
            if (decisions is null) return await Payment.PayFromPoolAsync(cost, context, ctx.Ct).ConfigureAwait(false);
            var available = new ManaAvailability(context);
            if (Payment.Availability(cost, context, available, subject) == ManaAffordability.Impossible)
                return null;

            if (multiplayer) decisions = new CostQuestions(decisions, ctx);
            var view = ctx.Game?.AsSeenBy(payer);
            if (!accepted)
            {
                var whether = new YesNo(payer, new DecisionContext(DecisionReason.PayCost, offer.Question)
                {
                    View = view,
                    Intent = offer.Intent,
                    Source = offer.Source,
                }) { Offer = offer };
                accepted = await decisions.Ask(whether, ctx.Ct).ConfigureAwait(false);
                if (!accepted) return null;
            }

            if (offer.Spend.IsCumulativeUpkeep
                && (subject is not Permanent || !ctx.SourceIsStillThatPermanent(subject)))
                return null;

            context = context with { Decisions = decisions };
            try
            {
                if (view is not null && offer.OtherCosts.Count > 0)
                    await Majik.Core.Game.SacrificeCostPrompt.ChooseForCostsAsync(
                        offer.OtherCosts.Where(part => !ObjectPayment.ConsumesObjects(part)),
                        payer, subject, decisions, view, ctx.Ct).ConfigureAwait(false);
                if (view is not null && (subject is not null || available.PaysByHand))
                    return await Payment.PayAsync(cost, context, subject, decisions, view, ctx.Ct).ConfigureAwait(false);

                return Payment.Propose(cost, context) is { } plan
                    ? await Payment.ExecuteAsync(cost, plan, context, view, ctx.Ct).ConfigureAwait(false) : null;
            }
            catch (CastCancelledException)
            {
                return null;
            }
        }
    }

    /// <summary>CR 118.2–5. Choose and pay any amount of one color while resolving.
    /// A refusal or cancelled payment is null. An acknowledged zero payment is zero.</summary>
    internal static async ValueTask<int?> PayAnyAmountOfColorAsync(Player payer, ICard source, ManaColor color,
        ResolutionContext context, string benefit, BotIntent intent)
    {
        var game = payer.Game;
        var channel = context.DecisionsOf(payer);
        if (payer.HasLost || channel is null) return null;
        var decisions = game is { Players.Count: > 2 } ? new CostQuestions(channel, context) : channel;
        var pip = ManaCost.OneOf(color).ToBraceString();
        var consent = false;
        while (!payer.HasLost)
        {
            try
            {
                var view = context.Game?.AsSeenBy(payer);
                var question = new DecisionContext(DecisionReason.PayCost, $"{source.Name}: pay any amount of {pip} to {benefit}?")
                {
                    Source = source, SourceName = source.Name, View = view, Intent = intent,
                };
                if (!consent)
                {
                    consent = await decisions.Ask(new YesNo(payer, question), context.Ct).ConfigureAwait(false);
                    if (!consent) return null;
                }

                var available = new ManaAvailability(PaymentContext.For(payer));
                ManaAffordability Probe(int amount) => amount == 0 ? ManaAffordability.Payable
                    : available.CanPayWithAnySource(ManaCost.OfColor(color, amount), ManaSpendContext.None, subject: source);

                // Size the bot's choice using the same payable cost that will be committed. It is
                // a suggestion, because a repeatable source can provide more than the sizing hint.
                var most = available.Potential;
                var least = 0;
                while (least < most)
                {
                    var probe = least + (int)(((long)most - least + 1) / 2);
                    var result = Probe(probe);
                    if (result == ManaAffordability.Stopped) break;
                    if (result == ManaAffordability.Payable) least = probe;
                    else most = probe - 1;
                }
                var amount = await decisions.Ask(new ChooseNumber(payer,
                    question with { Reason = DecisionReason.X, Prompt = $"How much {pip} will you pay?" })
                {
                    IsPaymentAmount = true,
                    UseGivenBounds = true,
                    Suggested = least,
                    CanPayAmount = amount => amount <= least || available.CanProceed(Probe(amount)),
                }, context.Ct).ConfigureAwait(false);
                if (amount == 0) return 0;
                var offer = PaymentOffer.MayPay(payer, ManaCost.OfColor(color, amount), source, benefit, intent);
                return await PayWithReceiptAsync(offer, context, accepted: true).ConfigureAwait(false) is { Paid: true } paid
                    ? paid.Spent.Count : null;
            }
            catch (CastCancelledException)
            {
                return null;
            }
            catch (DecisionInterrupted interrupted) when (game is { Players.Count: > 2 })
            {
                if (interrupted.Intake is { } point)
                    await game.DrainDeparturesAsync(point, context.Ct).ConfigureAwait(false);
                else
                    await game.TakeUpConcessionsAsync(DepartureBoundary.ResolutionChoice, context.Ct).ConfigureAwait(false);
                if (game.NextInTurnOrder(payer) is null) return null;
            }
        }
        return null;
    }

    // This procedure rebuilds the unpaid plan and keeps any accepted consent
    // after a departure. Payment already rolls back its provisional mana.
    private sealed class CostQuestions(IDecisions inner, ResolutionContext resolution) : IDecisions
    {
        public bool IsSeated(Player player) => inner.IsSeated(player);

        public Task<T> Ask<T>(Decision<T> decision, CancellationToken ct = default) =>
            inner.Ask(decision with
            {
                Context = resolution.ForObject(decision.Context, ChoiceOrigin.Cost),
                RetryAt = DepartureBoundary.ResolutionChoice,
            }, ct);
    }

    /// <summary>
    /// "Pay {cost} any number of times" (Bloodthirsty Adversary): asks again
    /// after each payment while the payer can pay; returns the number of times paid.
    /// </summary>
    public static async ValueTask<int> PayRepeatedlyAsync(PaymentOffer offer, ResolutionContext ctx, int maxPayments = 64)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var count = 0;
        while (count < maxPayments && await TryPayAsync(offer, ctx).ConfigureAwait(false)) count++;
        return count;
    }

    /// <summary>
    /// CR 118.3 — whether <paramref name="payer"/> could pay: the mana from the
    /// floating pool and any untapped source, and every other part.
    /// </summary>
    public static bool CanPay(Player payer, ManaCost mana, IReadOnlyList<ICost> otherCosts)
    {
        ArgumentNullException.ThrowIfNull(payer);
        return Payment.IsPayable(CostOf(payer, mana, otherCosts, what: null, ManaSpendContext.None), PaymentContext.For(payer));
    }

    private static TotalCost CostOf(Player payer, ManaCost mana, IReadOnlyList<ICost> otherCosts, string? what,
        ManaSpendContext spend, ICard? source = null) =>
        TotalCost.Of(otherCosts.Prepend(new ManaCostCost(mana)), payer, spend, what, source: source);
}
