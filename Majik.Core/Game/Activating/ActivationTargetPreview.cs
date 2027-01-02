using Majik.Core.Abilities;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Game.Activating;

/// <summary>
/// The target request activating an ability would prompt now (CR 601.2c,
/// 602.2b): the legal targets, narrowed to those whose total can be paid
/// (CR 601.2f-h), as <c>ActivationPipeline</c> asks for them. For a player
/// that weighs where it would aim before it activates (#3895); it chooses and
/// changes nothing.
/// </summary>
public static class ActivationTargetPreview
{
    /// <summary>The prompt for <paramref name="ability"/>'s one target request,
    /// for <see cref="GameContext.Self"/>; null when it does not have exactly
    /// one.</summary>
    public static TargetRequest? Single(ActivatedAbility ability, GameContext ctx, ContinuousEffectsService? layers)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(ctx);
        if (ability.TargetRequests is not [var request]) return null;
        var what = Activatable.Of(ability);
        var payer = new PaymentContext(ctx.Self, layers, ctx.Self.Bus);
        var proposal = new ActivationProposal { Activator = ctx.Self, What = what, Payer = payer, Costs = what.Costs };
        var mana = new ManaAvailability(payer);
        var payable = ActivationTotal.PayableTargets(proposal, mana);
        if (Casting.ComparisonCastX.CountsX(request) && Costs.VariableXCostExpansion.HasVariableX(what.Costs))
        {
            var pool = TargetXOptions.Candidates(request, ctx, new TargetChooser(ctx.Self, ability.Source));
            var smallest = Math.Max(1, what.MinimumX);
            var canChoose = smallest <= pool.Count || !request.CountIsX;
            var reachable = canChoose && mana.CanProceed(ActivationTotal.AffordabilityAtX(proposal, ctx, mana, smallest));
            return TargetCollection.PreviewActivation(request, ctx, ctx.Self, ability.Source, null, x: 0,
                reachable ? pool : []);
        }
        if (request.XComparison is not { } comparison || !Costs.VariableXCostExpansion.HasVariableX(what.Costs))
            return TargetCollection.PreviewActivation(request, ctx, ctx.Self, ability.Source, payable, x: 0);

        var chooser = new TargetChooser(ctx.Self, ability.Source);
        var answers = new Dictionary<int, bool>();
        var candidates = TargetXOptions.Candidates(request, ctx, chooser).Where(Reachable).ToArray();
        return TargetCollection.PreviewActivation(request, ctx, ctx.Self, ability.Source, null, x: 0, candidates);

        bool Reachable(object target)
        {
            if (comparison.MeasureOf(target) is not int value) return false;
            var (first, last) = comparison.Bounds(value);
            first = Math.Max(first, what.MinimumX);
            if (first > last) return false;
            var x = (int)first;
            if (payable is not null)
            {
                var costs = Costs.VariableXCostExpansion.Expand(what.Costs, x);
                var total = ActivationTotal.Of(what, costs, ctx.Self, [[target]]);
                return ActivationTotal.IsPayable(total, costs, payer, mana, ability.Source as Cards.ICard);
            }
            if (!answers.TryGetValue(x, out var affordable))
                answers[x] = affordable = mana.CanProceed(ActivationTotal.AffordabilityAtX(proposal, ctx, mana, x, checkTargets: false));
            return affordable;
        }
    }

    /// <summary>The largest X <paramref name="ability"/> could be activated with now (CR 107.3, 602.2b), as the engine would
    /// suggest it when it asks: taxes and what each mana may be spent on counted. Null when there is none.</summary>
    public static int? LargestX(ActivatedAbility ability, GameContext ctx, ContinuousEffectsService? layers)
    {
        ArgumentNullException.ThrowIfNull(ability);
        ArgumentNullException.ThrowIfNull(ctx);
        var what = Activatable.Of(ability);
        var payer = new PaymentContext(ctx.Self, layers, ctx.Self.Bus);
        return ActivationTotal.SuggestedX(new ActivationProposal { Activator = ctx.Self, What = what, Payer = payer, Costs = what.Costs },
            ctx, new ManaAvailability(payer));
    }
}
