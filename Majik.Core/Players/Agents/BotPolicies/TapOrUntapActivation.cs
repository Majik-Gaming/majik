using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class TapOrUntapActivation() : ActivationCheck(350, 350)
{
    internal static bool NamesChoice(IActivatedAbility ability) => Frame(ability) is not null;

    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        Worth(game, ability) is null or > 0;

    internal override bool Urgent(GameContext game, IActivatedAbility ability) =>
        Worth(game, ability) is > 0;

    internal static int? Worth(GameContext game, IActivatedAbility ability) =>
        Frame(ability) is { } frame ? Best(game, (ActivatedAbility)ability, frame) : null;

    private static ActivatedAbilityDef? Frame(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame, Source: Permanent }
            && TapOrUntapWorth.Affects(frame.Effect, 0) ? frame : null;

    private static int Best(GameContext game, ActivatedAbility ability, ActivatedAbilityDef frame)
    {
        if (ActivationTargetPreview.Single(ability, game, game.Self.Game?.Services.Effects) is not { } request) return 0;
        var source = (Permanent)ability.Source;
        var sacrifices = frame.Costs.Any(cost => cost is CostDef.SacrificeSelf);
        var spent = sacrifices || frame.Costs.Any(cost => cost is CostDef.TapSelf) ? source : null;
        var payment = sacrifices ? SacrificeTradePolicy.CostOfGivingUp(source)
            : DiscardPrice(game, ability);
        // A source that pays by tapping or sacrifice is unavailable to block. Keep it if it is the only ready blocker.
        if (spent is { IsTapped: false } && game.Combat is { BlockersDeclared: false }
            && !game.Self.Zones.Battlefield.CardsView.OfType<Permanent>().Any(other => other != source && !other.IsTapped
                && other.IsEffectivelyCreature()))
            payment = Math.Max(payment, UntapWorth.AttackersItCouldBlock(game, source)
                .Select(attacker => TapOrUntapWorth.BlockingValue(source, attacker)).DefaultIfEmpty().Max());
        if (payment == int.MaxValue) return 0;
        var pending = TapOrUntapWorth.PendingTargets(game);
        var best = 0;
        foreach (var candidate in request.LegalCandidates)
            if (candidate is Permanent target && pending?.Contains(target) != true)
                best = Math.Max(best, TapOrUntapWorth.Aim(game, frame.Effect, target, 0, spent, ability.Costs) - payment);
        return best;
    }

    private static int DiscardPrice(GameContext game, ActivatedAbility ability)
    {
        var payment = 0;
        foreach (var cost in ability.Costs)
        {
            if (cost is not IChooseCardToDiscardCost discard) continue;
            var eligible = discard.EligibleDiscards(game.Self);
            if (eligible.Count == 0) return int.MaxValue;
            var card = DiscardCostPolicy.Choose(game.Self, eligible, game);
            payment += DiscardCostPolicy.IsSurplusLand(game.Self, card) ? 1
                : Math.Max(CreatureSacrificeActivationPolicy.PointsPerCard, SacrificeTradePolicy.CardValue(card));
        }
        return payment;
    }
}
