using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game.Proposals;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Game.Casting;

/// <summary>CR 601.2h for a spell (<see cref="PayCostsStage{TProposal,TContext}"/>),
/// and what the spell keeps of its payment.</summary>
internal sealed class PayCosts : PayCostsStage<CastProposal, CastStageContext>, ICastStage
{
    Task<CastProposal> IStage<CastProposal, CastStageContext>.RunAsync(
        CastProposal proposal, CastStageContext context, CancellationToken ct) =>
        proposal.Assisting is null ? RunAsync(proposal, context, ct) : PayWithAssistAsync(proposal, context, ct);

    private async Task<CastProposal> PayWithAssistAsync(
        CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        proposal = await Assist.PayAsync(proposal, context.Game, context.Journal, ct).ConfigureAwait(false);
        return await RunAsync(proposal, context, ct).ConfigureAwait(false);
    }

    /// <summary>The dry run: 601.2g's has shown the total can be paid.</summary>
    public DryStep<CastProposal> DryRun(CastProposal proposal, CastDryContext context) => proposal;

    protected override async Task<CastProposal> ChooseAfterManaAsync(CastProposal proposal,
        CastStageContext context, CancellationToken ct)
    {
        if (proposal.GraveyardBeforeMana is { } before && proposal.ToPay is { ManaToPay.PlainGeneric: > 0 } paying)
        {
            // CR 601.2g-h, 702.66a: a mana ability can put new cards into this
            // graveyard. Ask before exiling any of them, keeping earlier choices.
            var newParts = await TotalCostPayments.ChooseAsync(proposal.Card, proposal.Caster,
                context.Game, paying, proposal.Additional, proposal.Alternative, proposal.Context!, ct, before)
                .ConfigureAwait(false);
            if (newParts.Count > 0)
            {
                var costWithDelve = paying.PaidWith(newParts)
                    .Leaving(TotalCostPayments.Remaining(paying.ManaToPay, newParts));
                var plan = Payment.PlanWith(costWithDelve, proposal.Context!, [], proposal.Plan.LifePips);
                proposal = proposal with { Additional = proposal.Additional.AddRange(newParts), ToPay = costWithDelve, Plan = plan };
            }
        }
        if (proposal.Additional.IsEmpty && proposal.Alternative is null) return proposal;
        if (proposal.Additional.Exists(part => part is ConvokeAdditionalCost)
            && !TotalCostPayments.HasConvoke(proposal.Card, proposal.Caster))
            throw new InvalidOperationException($"Cannot cast {proposal.Card.Name}: the spell lost convoke before payment (CR 702.51a).");
        var cost = await Payment.ChooseObjectPartsAsync(proposal.ToPay!, proposal.Context!, proposal.Card,
            proposal.Context!.Decisions!, context.Game, ct).ConfigureAwait(false);
        await AdditionalCostChooserPrompt.ChooseNonconsumingAsync(proposal.Additional, proposal.Caster,
            proposal.Context.Decisions!, context.Game, ct, proposal.Card).ConfigureAwait(false);
        return proposal with { ToPay = cost };
    }

    protected override CastProposal Paid(CastProposal proposal, PaymentReceipt receipt)
    {
        if (proposal.Assistance is { } help)
        {
            var triggers = help.SpendTriggers;
            if (receipt.SpendTriggers is { } casterTriggers && triggers is not null)
                triggers = [.. triggers, .. casterTriggers];
            receipt = receipt with
            {
                Spent = [.. help.Spent, .. receipt.Spent],
                SpendTriggers = triggers ?? receipt.SpendTriggers,
                CastRiders = help.CastRiders.AddRange(receipt.CastRiders),
            };
        }
        // Murktide Regent checks how many cards its completed cast delved.
        if (proposal.Card is Card card && proposal.Additional.Exists(part => part is DelveCost))
            card.SetPendingDelveExiledCount(proposal.Additional.OfType<DelveCost>().Sum(part => part.ReductionAmount));
        if (proposal.Payment is { } payment)
        {
            StampWhatWasSpent(proposal, receipt);
            payment.WhenPaid?.Invoke(receipt);
        }
        return proposal with { PaidObjects = receipt.PaidObjects, Spent = Majik.Core.Mana.ManaSpent.Of(receipt.Spent),
            SpendTriggers = receipt.SpendTriggers, CastRiders = receipt.CastRiders };
    }

    /// <summary>What the spell, and the permanent it becomes, knows about its
    /// payment: the colours spent (CR 702.44b, "{R}{R} was spent") and whether
    /// its madness cost was paid (CR 702.35c).</summary>
    private static void StampWhatWasSpent(CastProposal proposal, PaymentReceipt receipt)
    {
        if (proposal.Card is not Card card) return;
        card.SetPendingCastColorCounts(receipt.ColorCounts);
        if (proposal.Alternative is MadnessAlternativeCost)
        {
            card.MarkCastForMadness();
        }
        else
        {
            card.ClearCastForMadness();
        }
    }
}
