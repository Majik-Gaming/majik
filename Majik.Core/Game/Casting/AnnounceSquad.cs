using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;

namespace Majik.Core.Game.Casting;

/// <summary>CR 601.2b, 702.157b. Announce each squad instance before locking the total.</summary>
internal static class AnnounceSquad
{
    // Asked before the async method is entered, so that a spell without squad allocates nothing here.
    internal static bool AppliesTo(CastProposal proposal) =>
        proposal is { Payment: not null, Alternative: not FaceDownCastCost, Card: Card { PrintedSquad.IsEmpty: false } };

    internal static async Task<CastProposal> ChooseAsync(CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        var card = (Card)proposal.Card;
        var payment = proposal.Payment!.Context ?? PaymentContext.For(proposal.Caster);
        var bot = context.Agent is ICastJudgingAgent or ChannelAgent { Agent: ICastJudgingAgent };
        var mana = new ManaAvailability(payment, bot ? BotManaPolicy.MayTapOrSpend : null);
        var dry = new CastDryContext(context.Game, mana, null);
        var instances = card.PrintedSquad;
        var reserve = bot ? CastJudge.SquadFollowUp(proposal, dry, payment) : null;

        for (var index = 0; index < instances.Length; index++)
        {
            var instance = instances[index];
            var basis = proposal;
            var maximum = Maximum(CanPay, int.MaxValue / instance.Price.CheapestTotal);
            if (maximum == 0) continue;

            var label = instances.Length == 1 ? "Squad" : $"Squad {index + 1} of {instances.Length}";
            var subtotal = DetermineTotalCost.Cheapest(basis, dry).Mana;
            var question = new ChooseNumber(proposal.Caster, new DecisionContext(DecisionReason.X,
                $"{label}: how many times will you pay {instance.Price.ToBraceString()}? "
                + $"Current total {subtotal.ToBraceString()}, including any earlier payments.")
                { View = dry.Game, Source = card }, Max: maximum)
            {
                UseGivenBounds = true,
                Suggested = maximum,
            };

            var times = await AgentDecisions.Of(context.Agent).Ask(question, ct).ConfigureAwait(false);
            if (times == 0) continue;
            proposal = With(times);
            if (context.Stack.FindCast(card) is { } progress) progress.Additional = [.. proposal.Additional];

            bool CanPay(int count)
            {
                var with = With(count);
                // An unrestricted mana payment for both spells is a conservative witness for the bot.
                if (reserve is not null)
                    return CastJudge.CanFundBoth(payment.Search, basis.Caster, DetermineTotalCost.Cheapest(with, dry).Match, reserve);
                if (!mana.StoppedAtSearchLimit)
                {
                    var payable = ActivateManaAbilities.CanPayOption(with, dry);
                    if (!mana.StoppedAtSearchLimit || payable && !mana.PaysByHand) return payable;
                }
                return mana.PaysByHand && WithinReach(with, dry);
            }

            CastProposal With(int count) => basis with
            {
                Additional = basis.Additional.Add(new SquadAdditionalCost(new SquadPayment(instance, count))),
            };
        }
        return proposal;
    }

    // One search that stops at its limit ends the searching: each further one would take as long. A bot keeps the
    // largest number proved. A person pays by hand (CR 601.2g), so theirs is judged by the most the board could give.
    private static bool WithinReach(CastProposal proposal, CastDryContext dry) =>
        DetermineTotalCost.Cheapest(proposal, dry).Mana.CheapestTotal <= (long)dry.Mana.Potential
            + TotalCostPayments.KindsOn(proposal.Card, proposal.Caster)
                .Sum(kind => (long)kind.Candidates(proposal.Card, proposal.Caster).Count);

    // Each extra payment adds the same fixed symbols before reductions and minimums (CR 601.2f).
    // The affordable counts form a prefix. Bracket it, then halve the interval without retesting a count.
    internal static int Maximum(Func<int, bool> affordable, int limit)
    {
        var low = 0;
        var high = Math.Min(limit, 1);
        while (high > low && affordable(high))
        {
            low = high;
            high = (int)Math.Min(limit, high * 2L);
        }
        while (high - low > 1)
        {
            var middle = low + (high - low) / 2;
            if (affordable(middle)) low = middle;
            else high = middle;
        }
        return low;
    }
}
