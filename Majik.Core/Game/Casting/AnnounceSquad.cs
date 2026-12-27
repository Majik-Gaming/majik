using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;

namespace Majik.Core.Game.Casting;

/// <summary>CR 601.2b, 702.157b. Announce each squad instance before locking the total.</summary>
internal static class AnnounceSquad
{
    internal static async Task<CastProposal> ChooseAsync(CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        if (proposal.Payment is null || proposal.Alternative is FaceDownCastCost
            || proposal.Card is not Card { PrintedSquad.IsEmpty: false } card)
            return proposal;

        var payment = proposal.Payment.Context ?? PaymentContext.For(proposal.Caster);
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
                return reserve is null ? ActivateManaAbilities.CanPayOption(with, dry)
                    : CastJudge.CanFundBoth(payment.Search, basis.Caster, DetermineTotalCost.Cheapest(with, dry).Match, reserve);
            }

            CastProposal With(int count) => basis with
            {
                Additional = basis.Additional.Add(new SquadAdditionalCost(new SquadPayment(instance, count))),
            };
        }
        return proposal;
    }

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
