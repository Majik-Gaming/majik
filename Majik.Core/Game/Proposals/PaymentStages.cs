using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Payments;
using Majik.Core.Players;

namespace Majik.Core.Game.Proposals;

/// <summary>A proposal with a cost to pay: what CR 601.2g fills in and
/// CR 601.2h reads, for a spell and for an ability (CR 602.2b).</summary>
internal interface IPayingProposal
{
    Player PayingPlayer { get; }
    ICard? Source { get; }

    IReadOnlyList<IReadOnlyList<object>> Targets { get; }

    /// <summary>The cost as it is paid.</summary>
    TotalCost? ToPay { get; }

    PaymentPlan Plan { get; }

    PaymentContext? Context { get; }

    /// <summary>The mana abilities activated for it.</summary>
    ProducedMana? Mana { get; }
}

/// <summary>What the player decided about paying: the proposal with its
/// <see cref="IPayingProposal.Context"/>, <see cref="IPayingProposal.ToPay"/>
/// and <see cref="IPayingProposal.Plan"/>, and the mana cost the plan's mana
/// abilities are activated for.</summary>
internal sealed record PaymentChoice<TProposal>(TProposal Proposal, TotalCost Mana);

/// <summary>
/// CR 601.2g — "the player then has a chance to activate mana abilities. Mana
/// abilities must be activated before costs are paid." The player chooses the mana
/// abilities, which pay their own costs as they resolve. The journal records
/// which activations can be reversed if a later step refuses (CR 734.1).
/// </summary>
internal abstract class ManaAbilitiesStage<TProposal, TContext> : IStage<TProposal, TContext>
    where TProposal : IPayingProposal
    where TContext : StageContext
{
    public string Rule => "601.2g";

    public async Task<TProposal> RunAsync(TProposal proposal, TContext context, CancellationToken ct)
    {
        var player = proposal.PayingPlayer;
        var mana = new ProducedMana(player);
        context.Journal.Record(mana.Reverse);
        while (true)
        {
            PaymentChoice<TProposal>? choice = null;
            try
            {
                using var choices = new ProposalPipeline.ChoiceScope(player);
                choice = await ChooseHowToPayAsync(proposal, context, ct).ConfigureAwait(false);
            }
            catch (DecisionInterrupted) { }

            if (await ProposalPipeline.RefreshAsync(player, choice is not null, ct, proposal.Targets).ConfigureAwait(false))
            {
                ProposalPipeline.RequireLiveProposal(proposal);
                Recheck(proposal, context);
                if (choice is null || !Payment.Validate(choice.Mana, choice.Proposal.Plan, choice.Proposal.Context!).IsValid)
                    continue;
            }
            var (chosen, manaCost) = choice
                ?? throw new InvalidOperationException("No current payment plan (CR 601.2g).");
            try
            {
                var departures = player.Game?.DepartureCount;
                var refused = await Payment.ActivateForAsync(manaCost, chosen.Plan, chosen.Context!, mana, context.Game, ct,
                    proposal: true).ConfigureAwait(false);
                if (departures != player.Game?.DepartureCount)
                {
                    ProposalPipeline.RequireLiveProposal(proposal);
                    ProposalPipeline.RequireLiveTargets(proposal.Targets, context.Stack);
                    if (refused is not null)
                    {
                        Recheck(proposal, context);
                        continue;
                    }
                }
                if (refused is not null) throw new InvalidOperationException(refused.Failure);
                return Activated(chosen, mana);
            }
            catch (DecisionInterrupted retry)
            {
                await ProposalPipeline.RefreshAsync(player, answered: false, ct, proposal.Targets, retry.Intake).ConfigureAwait(false);
                ProposalPipeline.RequireLiveProposal(proposal);
                Recheck(proposal, context);
                // Replan using the actual pool. The journal still owns the
                // completed activations, which must never run again.
            }
        }
    }

    protected abstract Task<PaymentChoice<TProposal>> ChooseHowToPayAsync(
        TProposal proposal, TContext context, CancellationToken ct);

    protected abstract TProposal Activated(TProposal proposal, ProducedMana mana);

    protected abstract void Recheck(TProposal proposal, TContext context);
}

// CR 601.2h: both contributions to an assisted cast commit through the
// same payment stage, after mana abilities for both players have resolved.
internal static class ProposalPayment
{
    internal static ValueTask<PaymentReceipt> CommitAsync(
        TotalCost cost, PaymentPlan plan, PaymentContext context, ProducedMana mana, CancellationToken ct) =>
        Payment.PayActivatedAsync(cost, plan, context, mana, ct, proposal: true);
}

/// <summary>
/// CR 601.2h — "The player pays the total cost. ... Partial payments are not
/// allowed." The one place a proposal's costs are paid, with the objects still available
/// after every mana ability.
/// </summary>
internal abstract class PayCostsStage<TProposal, TContext> : IStage<TProposal, TContext>
    where TProposal : IPayingProposal
    where TContext : StageContext
{
    public string Rule => "601.2h";

    public async Task<TProposal> RunAsync(TProposal proposal, TContext context, CancellationToken ct)
    {
        var player = proposal.Context!.Payer;
        while (true)
        {
            var answered = false;
            var chosen = proposal;
            try
            {
                using var choices = new ProposalPipeline.ChoiceScope(player);
                chosen = await ChooseAfterManaAsync(proposal, context, ct).ConfigureAwait(false);
                answered = true;
            }
            catch (DecisionInterrupted) { }

            if (await ProposalPipeline.RefreshAsync(player, answered, ct, proposal.Targets).ConfigureAwait(false))
            {
                ProposalPipeline.RequireLiveProposal(proposal);
                continue;
            }
            proposal = chosen;
            break;
        }
        var before = PaidCosts.Remember(proposal.ToPay!, proposal.Plan, proposal.Context!);
        if (before is not null) context.Journal.Record(before.Undo);
        var departures = player.Game?.DepartureCount;
        var receipt = await ProposalPayment.CommitAsync(
            proposal.ToPay!, proposal.Plan, proposal.Context!, proposal.Mana!, ct).ConfigureAwait(false);
        if (!receipt.Paid) throw new InvalidOperationException(receipt.Failure);
        if (departures != player.Game?.DepartureCount)
        {
            try { ProposalPipeline.RequireLiveProposal(proposal); }
            catch (InvalidOperationException)
            {
                if (before is null) player.RefundMana(receipt.Spent);
                throw;
            }
        }
        before?.Paid();
        return Paid(proposal, receipt);
    }

    protected virtual Task<TProposal> ChooseAfterManaAsync(TProposal proposal, TContext context, CancellationToken ct) => Task.FromResult(proposal);

    /// <summary>What the object being proposed keeps of its payment.</summary>
    protected virtual TProposal Paid(TProposal proposal, PaymentReceipt receipt) => proposal;
}
