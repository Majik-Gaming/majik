using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game.Proposals;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Spells;
using Majik.Core.Targeting;

namespace Majik.Core.Game.Casting;

/// <summary>CR 601.2c — the targets of each chosen mode, in declaration order.</summary>
internal sealed class ChooseTargets : ICastStage
{
    public string Rule => "601.2c";

    public Task<CastProposal> RunAsync(CastProposal proposal, CastStageContext context, CancellationToken ct) =>
        AnnounceAsync(proposal, context, ct);

    internal static async Task<CastProposal> AnnounceAsync(
        CastProposal proposal, CastStageContext context, CancellationToken ct, bool divide = false)
    {
        var inProgress = context.Stack.FindCast(proposal.Card);
        Action<IReadOnlyList<IReadOnlyList<object>>>? progress =
            inProgress is null ? null : slots => inProgress.Targets = slots;
        var (requests, count) = ChosenRequirements(proposal.Definition, proposal.Modes);
        var (payable, pricing) = PayableTargets(proposal, context);
        var earlier = divide ? proposal.Targets.ToArray() : null;
        var announced = await TargetCollection.AnnounceAsync(requests, proposal.Card, context.Game,
            context.Agent, proposal.Caster, ct, action: "cast", progress: progress,
            payable: payable, x: proposal.X ?? 0,
            requirementTotal: count, division: proposal.Definition.DamageDivision, pricing: pricing,
            prior: divide ? proposal.Targets : null, announceDivision: divide).ConfigureAwait(false);
        if (inProgress is not null) inProgress.Targets = announced.Targets.ToArray();
        if (proposal.Card is Card concrete && announced.Targets.Count > 0)
            concrete.SetPendingCastTargets(announced.Targets);
        var chosen = earlier is not null && earlier.SequenceEqual(announced.Targets, ReferenceEqualityComparer.Instance)
            ? proposal.Targeting
            : Stack.OntoTheStack.CaptureTargets(proposal.Caster, proposal.Card, announced.Targets);
        return proposal with { Targets = announced.Targets, Division = announced.Division, Targeting = chosen };
    }

    /// <summary>The dry run: enough legal targets exist, by the evaluation the
    /// prompts collect from. A gift may widen what can be targeted
    /// (CR 702.174), so the promise is tried too.</summary>
    public DryStep<CastProposal> DryRun(CastProposal proposal, CastDryContext context)
    {
        var (card, definition) = (proposal.Card, proposal.Definition);
        // The dry run retains a minimum positive X for pricing. It is not
        // the choice that will be announced for the target (CR 601.2b–c).
        var knownX = proposal.FixedX ?? (proposal.Alternative as IAlternativeCostWithX)?.X
            ?? (proposal.X == 0 ? 0 : null);
        if (Targeting.TargetFeasibility.HasLegalTargets(definition, context.Game, card, knownX)) return proposal;
        if (card is IGiftClause && card is Card { HasGiftPromised: false } gift)
        {
            gift.SetHasGiftPromised(true);
            try
            {
                if (Targeting.TargetFeasibility.HasLegalTargets(definition, context.Game, card, knownX)) return proposal;
            }
            finally
            {
                gift.SetHasGiftPromised(false);
            }
        }
        return new(proposal, $"Cannot cast {card.Name}: there are not enough legal targets (CR 601.2c).");
    }

    /// <summary>For a total that depends on the target
    /// (<see cref="TargetPricedCost"/>): a cast with priority offers the
    /// targets whose total can be paid.</summary>
    private static (Func<object, bool>? Check, ManaAvailability? Pricing) PayableTargets(
        CastProposal proposal, CastStageContext context)
    {
        if (!proposal.WithPriority || proposal.Card is not Card card
            || !TargetPricedCost.Applies(card, proposal.Definition)
            || proposal.Definition.TargetRequests[0].MaxTargets != 1) return default;
        var mana = new ManaAvailability(proposal.Payment!.Context);
        var spend = CastSpend.For(card, proposal.Caster, proposal.Alternative, proposal.Additional, chosenX: proposal.X);
        return (target => TargetPricedCost.With(card, [target], () => mana.CanPayWithAnySource(
            CostReduction.TotalCost(card, proposal.Caster, context.Game.AllPlayers, proposal.Alternative,
                proposal.Additional, xValue: proposal.X, activePlayer: context.Game.ActivePlayer),
            spend, card)), mana);
    }

    // CR 700.2d. Keep the effect layout, including empty slots for unchosen modes.
    private static (IReadOnlyList<TargetRequest?> Requests, int? Count) ChosenRequirements(
        SpellDefinition definition, IReadOnlyList<int> chosenModes)
    {
        var requests = definition.TargetRequests;
        var modeCount = definition.Modes.Count;
        if (modeCount == 0 || chosenModes.Count == 0) return (requests, null);
        TargetRequest?[] chosen;
        if (requests.Count > 0 && requests.All(r => r.ModeIndex.HasValue))
        {
            var offsets = ModalTargetLayout.Offsets(modeCount, requests, out var slotCount);
            chosen = new TargetRequest?[slotCount];
            foreach (var request in requests)
            {
                var mode = request.ModeIndex!.Value;
                if (mode < 0 || mode >= modeCount) continue;
                var slot = offsets[mode]++;
                if (chosenModes.Contains(mode)) chosen[slot] = request.AsChosenMode();
            }
        }
        else if (requests.Count == modeCount)
        {
            chosen = new TargetRequest?[modeCount];
            foreach (var mode in chosenModes)
                if (mode >= 0 && mode < modeCount) chosen[mode] = requests[mode].AsChosenMode();
        }
        else return (requests, null);
        return (chosen, chosen.Count(r => r is { MaxTargets: > 0 }));
    }
}
