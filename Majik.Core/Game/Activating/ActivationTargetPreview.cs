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
        return TargetCollection.PreviewActivation(request, ctx, ctx.Self, ability.Source,
            ActivationTotal.PayableTargets(proposal, new ManaAvailability(payer)));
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
