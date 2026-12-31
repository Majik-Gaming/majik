using Majik.Core.Decisions;
using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Proposals;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.2g for a spell (<see cref="ManaAbilitiesStage{TProposal,TContext}"/>):
/// what is asked before the mana abilities are activated is what delve,
/// improvise and convoke pay and which mana abilities to activate.
/// </summary>
internal sealed class ActivateManaAbilities : ManaAbilitiesStage<CastProposal, CastStageContext>, ICastStage
{
    Task<CastProposal> IStage<CastProposal, CastStageContext>.RunAsync(
        CastProposal proposal, CastStageContext context, CancellationToken ct) =>
        proposal.Payment is not null && proposal.Total is { Mana.PlainGeneric: > 0 } && Assist.Has(proposal.Card)
            ? RunWithAssistAsync(proposal, context, ct)
            : RunAsync(proposal, context, ct);

    private async Task<CastProposal> RunWithAssistAsync(
        CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        var helper = await Assist.PrepareAsync(proposal, context, ct).ConfigureAwait(false);
        if (helper is null)
        {
            var payment = proposal.Payment!.Context ?? PaymentContext.For(proposal.Caster);
            var dry = new CastDryContext(context.Game, new ManaAvailability(payment), null);
            if (!CanPay(proposal, dry, proposal.Total!, allowAssist: false))
                throw Assist.Unpaid(proposal.Card);
        }
        return await RunAsync(helper is null ? proposal : proposal with { Assisting = helper }, context, ct)
            .ConfigureAwait(false);
    }

    protected override CastProposal Activated(CastProposal proposal, ProducedMana mana) => proposal with { Mana = mana };

    protected override void Recheck(CastProposal proposal, CastStageContext context)
    {
        if (proposal.GiftRecipient is { HasLost: true }
            || CheckLegality.WhyCantCast(proposal) is not null)
            throw new InvalidOperationException($"Cannot cast {proposal.Card.Name}: the announcement is no longer legal (CR 601.2e).");

        var payment = proposal.Payment?.Context ?? PaymentContext.For(proposal.Caster);
        var total = proposal.Payment is null ? proposal.Total!.WithoutMana() : proposal.Total!;
        if (!CanPay(proposal, new CastDryContext(context.Game, new ManaAvailability(payment), null), total))
            throw new InvalidOperationException($"Cannot cast {proposal.Card.Name}: the locked cost cannot be paid (CR 601.2g).");
    }

    protected override async Task<PaymentChoice<CastProposal>> ChooseHowToPayAsync(
        CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        var (card, caster, alternative, payment) = (proposal.Card, proposal.Caster, proposal.Alternative, proposal.Payment);
        var (agent, ctx) = (context.Agent, context.Game);
        var paymentContext = (payment?.Context ?? PaymentContext.For(caster)) with { Decisions = AgentDecisions.Of(agent) };

        // CR 702.51a / 702.66a / 702.126a — what pays part of the locked-in total.
        var parts = await TotalCostPayments.ChooseAsync(
            card, caster, ctx, proposal.Total!, proposal.Additional, alternative, paymentContext, ct).ConfigureAwait(false);
        var additional = proposal.Additional.AddRange(parts);
        var total = proposal.Total!.PaidWith(parts);
        if (parts.Count > 0) total = total.WithSpend(CastSpend.For(card, caster, alternative, additional, proposal.X));
        RequireEachPartPaysOneMana(card, total);
        if (!total.PaidAnotherWay.IsEmpty)
            total = await ChooseManaRemainderAsync(total, card, context, paymentContext, ct).ConfigureAwait(false);

        var cost = proposal.Assisting is null ? total
            : await Assist.PlanCasterManaAsync(proposal, context, total, paymentContext, ct).ConfigureAwait(false);
        var plan = PaymentPlan.Empty;
        if (payment is null)
        {
            await AgentDecisions.Of(agent).Ask(new Pay(
                caster,
                new DecisionContext(DecisionReason.Mana) { View = ctx, Source = card },
                new PaymentRequest(cost, paymentContext, card)), ct).ConfigureAwait(false);
            cost = cost.WithoutMana();
        }
        else if (payment.AsksPlayer || PaymentRequest.HasFloatingChoice(cost, paymentContext)
            || PaymentPreference.LeavesAChoice(cost, paymentContext))
        {
            // CR 601.2h — a cast in an effect can still care which mana pays.
            plan = await CastPayment.ChooseAsync(cost, paymentContext, card, context.Stack.FindCast(card)?.Id,
                agent, ctx, ct: ct).ConfigureAwait(false);
        }
        else if (!cost.ManaToPay.IsZero)
        {
            plan = Majik.Core.Payments.Payment.Propose(cost, paymentContext)
                ?? await Majik.Core.Payments.Payment.AskAsync(
                    new PaymentRequest(cost, paymentContext, card), Majik.Core.Decisions.AgentDecisions.Of(agent), ctx, ct).ConfigureAwait(false)
                ?? throw new InvalidOperationException($"Cannot cast {card.Name}: mana payment failed (CR 601.2h).");
        }

        return new(proposal with
        {
            Additional = additional,
            Total = total,
            Context = paymentContext,
            ToPay = cost.WithComponents(additional),
            BeforeAssist = proposal.Assisting is null ? null : total.ManaToPay,
            Plan = plan,
            GraveyardBeforeMana = !plan.Activations.IsEmpty && cost.ManaToPay.PlainGeneric > 0
                && !proposal.Additional.Exists(part => part is DelveCost)
                && TotalCostPayments.HasKind(card, caster, "Delve")
                ? caster.Zones.Graveyard.GetCards().OfType<Card>().Select(c => c.Ref).ToHashSet()
                : null,
        }, cost);
    }

    /// <summary>
    /// The dry run: some way pays the locked-in total — the mana alone, or
    /// with delve, improvise or convoke paying part of it (the payments the
    /// live step asks for), leaving enough sources after what a sacrifice cost
    /// takes. What an alternative cost takes is judged at 601.2a
    /// (<see cref="IAlternativeCost.CanCastFor"/>): its choices are not made yet.
    /// </summary>
    public DryStep<CastProposal> DryRun(CastProposal proposal, CastDryContext context)
    {
        if (proposal.Additional.Exists(c => c is IChooseCostOption))
        {
            var choices = proposal.Additional.OfType<IChooseCostOption>().Distinct(ReferenceEqualityComparer.Instance)
                .Cast<IChooseCostOption>().ToArray();
            if (SacrificeCostPrompt.PayableOptions(choices, 0, proposal.Caster, proposal.Card,
                () => CanPayOption(proposal, context)).Any()) return proposal;
            return new(proposal, $"Cannot cast {proposal.Card.Name}: no payable cost option (CR 601.2b).");
        }
        if (Payable(proposal, context, proposal.Total!, out var symbolPrice))
            return symbolPrice is null ? proposal : proposal with { PayableOfferPrice = symbolPrice };
        if (ThresholdPrice(proposal, context) is { } threshold)
            return proposal with { PayableOfferPrice = threshold };
        // CR 702.180b — else with one creature tapped.
        if (HarmonizeChoice.FirstPayable(proposal, context) is { } tapped) return tapped;
        return new(proposal,
            $"Cannot cast {proposal.Card.Name}: its total cost {proposal.Total!.Mana.ToBraceString()} cannot be paid (CR 601.2g-h).");
    }

    internal static bool CanPayOption(CastProposal proposal, CastDryContext context, bool skipMana = false)
    {
        var total = DetermineTotalCost.Cheapest(proposal, context);
        return CanPayBeforeAnnouncement(proposal, context, skipMana ? total.WithoutMana() : total);
    }

    private static bool CanPayBeforeAnnouncement(CastProposal proposal, CastDryContext context, TotalCost total) =>
        Payable(proposal, context, total, out _);

    private static bool Payable(CastProposal proposal, CastDryContext context, TotalCost total, out ManaCost? symbolPrice)
    {
        symbolPrice = null;
        if (proposal.Announced is not null || !AnnouncedSymbols.In(total.Mana)
            || !(total.NeedsSymbolChoice || AnnounceChoices.MayAnnounceSymbols(proposal)))
            return CanPay(proposal, context, total);
        foreach (var (_, candidate) in AnnounceChoices.PayableAnnouncements(proposal, context, total.Mana))
        {
            if (total.NeedsSymbolChoice) symbolPrice = candidate.Mana;
            return true;
        }
        return false;
    }

    private static ManaCost? ThresholdPrice(CastProposal proposal, CastDryContext context)
    {
        if (proposal.X is not null || !proposal.Total!.Mana.HasX || !proposal.Definition.XInManaCost) return null;
        ManaCost? lowest = null;
        foreach (var x in CostReduction.DiscountThresholds(proposal.Card, proposal.Caster, context.Game))
        {
            var trial = proposal with { X = x };
            if (CheckLegality.WhyCantCast(trial) is not null || new ChooseTargets().DryRun(trial, context).Refused is not null) continue;
            var total = DetermineTotalCost.Cheapest(trial, context);
            if (Payable(trial, context, total, out var symbolPrice) && (symbolPrice ?? total.Mana) is { } price
                && (lowest is null || price.CheapestTotal < lowest.CheapestTotal)) lowest = price;
        }
        return lowest;
    }

    internal static bool CanPay(CastProposal proposal, CastDryContext context, TotalCost total, bool allowAssist = true,
        Func<Player, bool>? useHelper = null)
    {
        var (card, caster, alternative) = (proposal.Card, proposal.Caster, proposal.Alternative);
        var spend = total.Spend;
        if (total.PaidAnotherWay.IsEmpty) return CanFinish(total.Mana, null);

        // A caller may have named creatures up front. A branch cannot
        // discard those taps or substitute another creature.
        if (PartPaymentProblem(total) is not null) return false;
        foreach (var left in TotalCostPayments.Rests(total.Mana, total.PaidAnotherWay))
            if (CanFinish(left, total.PaidAnotherWay)) return true;
        return false;

        bool CanFinish(ManaCost left, IReadOnlyList<IPaysPartOfTotal>? already)
        {
            if (WithCaster(left, already)) return true;
            if (!allowAssist || left.PlainGeneric == 0 || !Assist.Has(card)) return false;
            foreach (var helper in context.Game.AllPlayers)
            {
                if (helper == caster || !helper.IsInGame || useHelper?.Invoke(helper) == false) continue;
                var share = Assist.MostAvailable(helper, total, left.PlainGeneric, publicSources: useHelper is not null);
                if (share > 0 && WithCaster(Assist.Remaining(left, share), already)) return true;
            }
            return false;
        }

        bool WithCaster(ManaCost left, IReadOnlyList<IPaysPartOfTotal>? already)
        {
            if (context.Mana.CanPayOrAnnounceManually(Matched(total, left), spend)) return true;
            // CR 601.2g-h — some objects, each paying for one mana, leave what
            // the mana pays with them set aside: the one search, over every source.
            var kinds = TotalCostPayments.KindsOn(card, caster);
            if (kinds.Count == 0) return false;
            var carried = already ?? [];
            kinds = kinds.Where(kind => !carried.Any(p => p.GetType() == kind.Build(card, []).GetType())).ToList();
            if (kinds.Count == 0) return false;
            if (TotalCostPayments.GranterNeededBy(card, caster, kinds) is not { } granter) return Exists(kinds, spend);
            var own = TotalCostPayments.KindsOn(card);
            var ownKinds = kinds.Where(own.Contains).ToList();
            return Exists(kinds, spend.Taking([granter])) || (ownKinds.Count > 0 && Exists(ownKinds, spend));

            bool Exists(IReadOnlyList<TotalCostPaymentKind> with, ManaSpendContext under) =>
                TotalCostPayments.SearchFor(card, caster, left, total, under, carried.SelectMany(p => p.PaidWith),
                    with, alternative, context.Mana).Exists();
        }
    }

    private static ManaCost Matched(TotalCost total, ManaCost rest) =>
        total.SpendAsAnyColor ? rest.WithColoredFoldedToGeneric() : rest;

    /// <summary>CR 702.51a — the caster chooses between distinct payable
    /// remainders. If none is payable, keep the first assignment for the
    /// usual mana-payment refusal and reversal (CR 734.1).</summary>
    private static async ValueTask<TotalCost> ChooseManaRemainderAsync(TotalCost total, ICard card,
        CastStageContext context, PaymentContext payment, CancellationToken ct)
    {
        var rests = TotalCostPayments.Rests(total.Mana, total.PaidAnotherWay);
        if (rests.Count == 1) return total;

        var undominated = ConvokeAssignment.Undominated(rests);
        if (undominated.Count == 1 && ReferenceEquals(undominated[0], rests[0])) return total;

        var distinct = undominated
            .Select(rest => (Remaining: rest, Match: Matched(total, rest)))
            // ManaCost equality omits hybrid and Phyrexian symbols.
            .DistinctBy(option => option.Match.ToBraceString()).ToList();
        if (distinct.Count == 1 && ReferenceEquals(distinct[0].Remaining, rests[0])) return total;

        var allMana = new ManaAvailability(payment);
        var hasOtherSources = allMana.Abilities.Any(source => source.Abilities.Any(a => !BotManaPolicy.MayTapOrSpend(a)));
        var botMana = hasOtherSources ? new ManaAvailability(payment, BotManaPolicy.MayTapOrSpend) : allMana;
        var payable = new List<(ManaCost Remaining, bool BotPays)>();
        foreach (var (rest, match) in distinct)
        {
            // A witness using the bot's sources also proves the any-source question.
            var botResult = Probe(botMana, match);
            var allResult = hasOtherSources && botResult != ManaAffordability.Payable ? Probe(allMana, match) : botResult;
            if (allMana.CanProceed(allResult)) payable.Add((rest, botResult == ManaAffordability.Payable));
        }
        if (payable.Count == 0) return total.Leaving(rests[0]);
        if (payable.Count == 1) return total.Leaving(payable[0].Remaining);

        var ordered = payable.OrderByDescending(p => p.BotPays).Select(p => p.Remaining).ToList();
        var options = ordered.Select((rest, i) => new CostOption(i, $"pay {rest.ToBraceString()}", IsMana: true));
        var chosen = await AgentDecisions.Of(context.Agent).Ask(DeclarativeChoice.Of(payment.Payer, context.Game,
            new ChoiceRequest(ChoiceKind.PickN,
                $"Convoke: choose the mana left to pay, or none for {ordered[0].ToBraceString()} (CR 702.51a)",
                Min: 0, Max: 1, Candidates: options.Cast<object>().ToList(), Intent: BotIntent.CostOption, Optional: true)
            {
                Chooser = payment.Payer,
                Cancellable = true,
            }), ct).ConfigureAwait(false);
        var index = chosen.Count == 0 ? 0 : ((CostOption)chosen[0]).Index;
        return total.Leaving(ordered[index]);

        ManaAffordability Probe(ManaAvailability mana, ManaCost match) => mana.CanPayWithAnySource(match, total.Spend, card);
    }

    /// <summary>CR 601.2h — each exiled card or tapped permanent pays one mana:
    /// a payment that names more than the total has mana for is refused.</summary>
    private static void RequireEachPartPaysOneMana(ICard card, TotalCost total)
    {
        if (PartPaymentProblem(total) is { } why)
            throw new InvalidOperationException($"Cannot cast {card.Name}: {why}");
    }

    private static string? PartPaymentProblem(TotalCost total)
    {
        var left = total.Mana;
        foreach (var part in total.PaidAnotherWay)
        {
            var paid = part.ManaPaid(left);
            if (paid != part.PaidWith.Count)
                return $"{part.Description} names {part.PaidWith.Count} to pay with, "
                    + $"but only {paid} mana of {left} can be paid that way (CR 601.2h).";
            left = part.PayPartOf(left);
        }
        return null;
    }
}
