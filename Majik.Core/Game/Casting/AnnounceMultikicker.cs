using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;

namespace Majik.Core.Game.Casting;

/// <summary>CR 601.2b, 702.33c. Choose a multikicker count before targets and pay it with the base cast.</summary>
internal static class AnnounceMultikicker
{
    internal static bool AppliesTo(CastProposal proposal) =>
        proposal is { Payment: not null, Alternative: not (FaceDownCastCost or IFaceCastCost),
            Card: Card { PrintedKickers: [{ Repeatable: true }] } }
        && KickerChoices.Of(proposal.Additional).Total == 0;

    internal static async Task<CastProposal> ChooseAsync(
        CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        var card = (Card)proposal.Card;
        var price = card.PrintedKickers[0];
        var manaPrice = price.Mana!;
        var payment = proposal.Payment!.Context ?? PaymentContext.For(proposal.Caster);
        var bot = context.Agent is ICastJudgingAgent or ChannelAgent { Agent: ICastJudgingAgent };
        var mana = new ManaAvailability(payment, bot ? BotManaPolicy.MayTapOrSpend : null);
        var dry = new CastDryContext(context.Game, mana, null);
        // A bot keeps the mana for a second spell worth casting, as it does for squad.
        var reserve = bot ? CastJudge.SquadFollowUp(proposal, dry, payment) : null;
        var limit = (int.MaxValue - DetermineTotalCost.Cheapest(proposal, dry).Mana.CheapestTotal) / manaPrice.CheapestTotal;
        var maximum = AnnounceSquad.Maximum(count => !mana.StoppedAtSearchLimit && CanPay(count)
            && (!mana.StoppedAtSearchLimit || !mana.PaysByHand), limit);
        var manual = mana.StoppedAtSearchLimit && mana.PaysByHand;
        if (maximum == 0 && !manual) return proposal;

        var times = await AgentDecisions.Of(context.Agent).Ask(
            new ChooseNumber(proposal.Caster, new DecisionContext(DecisionReason.X,
                $"Multikicker: how many times will you pay {price.ManaText}?")
                { View = context.Game, Source = card }, Max: manual ? null : maximum)
            {
                IsPaymentAmount = true,
                UseGivenBounds = true,
                Suggested = maximum,
                CanPayAmount = manual ? count => count <= maximum || count <= limit && CanPay(count) : null,
            }, ct).ConfigureAwait(false);
        if (times == 0) return proposal;
        var announced = With(times);
        if (context.Stack.FindCast(card) is { } progress) progress.Additional = announced.Additional;
        return announced with { Definition = announced.Definition.AsAnnounced(announced.Additional, announced.Alternative) };

        bool CanPay(int count) => reserve is null
            ? ActivateManaAbilities.CanPayOption(With(count), dry)
            : CastJudge.CanFundBoth(payment.Search, proposal.Caster, DetermineTotalCost.Cheapest(With(count), dry).Match, reserve);

        CastProposal With(int count) => proposal with
        {
            Additional = proposal.Additional.Add(new KickerPayment(proposal.BeforeCast ?? card.Ref, 0, price, count)),
        };
    }
}
