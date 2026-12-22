using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.2b, 702.180b — the creature tapped for a harmonize cast. Only a
/// creature that leaves the cast payable is offered, and declining is offered
/// only when the cast is payable without one. The offer asks the same question
/// (<see cref="FirstPayable"/>), one creature at a time: at most one check for
/// each creature, plus the one with none, and never a search over sets.
/// </summary>
internal static class HarmonizeChoice
{
    /// <summary>The offer's dry run: the proposal with the first creature, the
    /// most reducing first, that makes it payable; null when none does or the
    /// cast is not a harmonize cast. The check with no creature is the
    /// caller's.</summary>
    public static CastProposal? FirstPayable(CastProposal proposal, CastDryContext context)
    {
        if (proposal.Alternative is not HarmonizeAlternativeCost
            || proposal.Additional.Exists(c => c is HarmonizeTapCost)) return null;
        foreach (var creature in HarmonizeTapCost.Candidates(proposal.Caster, genericToReduce: null))
        {
            // A creature with no power takes nothing off.
            if (creature.GetEffectivePower() <= 0) break;
            var with = proposal with { Additional = proposal.Additional.Add(new HarmonizeTapCost(proposal.Card, creature)) };
            var total = DetermineTotalCost.Cheapest(with, context);
            if (ActivateManaAbilities.CanPay(with, context, total)) return with with { Total = total };
        }
        return null;
    }

    /// <summary>Ask the caster; null when nothing is tapped.</summary>
    public static async Task<HarmonizeTapCost?> ChooseAsync(
        CastProposal proposal, CastStageContext context, CancellationToken ct)
    {
        var (card, caster, ctx) = (proposal.Card, proposal.Caster, context.Game);
        var x = proposal.FixedX ?? Math.Max(0, CostReduction.LeastAllowedX(card, caster, proposal.Alternative) ?? 0);
        var hasX = proposal.Alternative!.AlternativeManaCost.HasX;
        var generic = hasX ? (int?)null
            : CostReduction.TotalCost(card, caster, ctx.AllPlayers, proposal.Alternative, proposal.Additional,
                activePlayer: ctx.ActivePlayer).Generic;
        var trial = new CastDryContext(ctx,
            new ManaAvailability(proposal.Payment?.Context ?? PaymentContext.For(caster)), null);

        bool Payable(HarmonizeTapCost? tap)
        {
            // A harness that charges no mana reads only the creatures.
            if (proposal.Payment is null) return true;
            var with = proposal with { X = x };
            if (tap is not null) with = with with { Additional = with.Additional.Add(tap) };
            return ActivateManaAbilities.CanPay(with, trial, DetermineTotalCost.Cheapest(with, trial));
        }

        var offered = HarmonizeTapCost.Candidates(caster, generic)
            .Where(creature => Payable(new HarmonizeTapCost(card, creature)))
            .ToList();
        if (offered.Count == 0) return null;
        var required = !Payable(null);
        // A bot taps when it must, to make {X} larger, or when tapping loses
        // nothing; otherwise it keeps the creature.
        var free = offered.FirstOrDefault(c => c.GetEffectivePower() > 0 && TotalCostPayments.TapRank(c) == 0);
        var answer = required || hasX && offered[0].GetEffectivePower() > 0 ? offered[0] : free;

        var picks = await AgentDecisions.Of(context.Agent).Ask(DeclarativeChoice.Of(caster, ctx, new ChoiceRequest(
            ChoiceKind.PickN,
            $"Harmonize: tap a creature you control to make {card.Name} cost that much less (CR 702.180b)",
            Min: required ? 1 : 0,
            Max: 1,
            Candidates: offered.Cast<object>().ToList(),
            Intent: BotIntent.TotalCostPayment,
            Optional: !required)
        {
            Chooser = caster,
            Cancellable = true,
            HarmonizeAnswer = answer is null ? [] : [answer],
        }), ct).ConfigureAwait(false);
        return picks.Count == 0 ? null : new HarmonizeTapCost(card, (Permanent)picks[0]);
    }
}
