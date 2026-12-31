using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Rules;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Value a card from a shown library prefix using the same mana forecast as outside-card picks.</summary>
internal static class TopSelection
{
    internal static ICard? Pick(Player self, IReadOnlyList<ICard> eligible) => eligible.Count switch
    {
        0 => null,
        1 => eligible[0],
        _ => OutsideCardPolicy.Best(self, eligible),
    };

    internal static ICard? PickTimedExile(Player self, IReadOnlyList<ICard> eligible, IReadOnlyList<ICard> playable) =>
        Pick(self, playable.Count == 0 ? eligible : playable);

    internal static bool HasMainInWindow(GameContext game, Player player, ExilePlayExpiry expiry) =>
        expiry == ExilePlayExpiry.EndOfYourNextTurn
        || game.ActivePlayer == player && game.CurrentPhase is { } step && step < StepStateType.End
        || expiry == ExilePlayExpiry.UntilYourNextEndStep;

    // Before the look, only counts are public.
    internal static int Gain(GameContext game, EffectDef.LookAndTakeToHand look) =>
        game.Self.Zones.Library.Count > (look.Reveals ? look.Count : 1)
            ? CreatureSacrificeActivationPolicy.PointsPerCard : 0;

    internal static int Gain(GameContext game, EffectDef.ExileTopForPlay exile)
    {
        if (exile.Count is not QuantityDef.Fixed count
            || game.CurrentPhase is not null && !HasMainInWindow(game, game.Self, exile.Expiry)) return 0;
        var cards = Math.Min(exile.ChooseOne ? 1 : count.Value, game.Self.Zones.Library.Count);
        // Use only the public count. A top card with a deadline is worth less than a card in hand.
        return Math.Max(0, cards) * (CreatureSacrificeActivationPolicy.PointsPerCard / 2);
    }

    internal static bool Allows(GameContext game, IActivatedAbility ability)
    {
        if (ability is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.ExileTopForPlay exile } })
            return game.Self.Zones.Library.Count > 0 && HasMainInWindow(game, game.Self, exile.Expiry);
        if (ability is not ActivatedAbility
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.LookAndTakeToHand look } frame,
                Source: Permanent source,
            }) return true;
        if (Gain(game, look) == 0) return false;

        if (frame.Costs.Any(cost => cost is CostDef.SacrificeSelf)
            && CurrentCharacteristics.HasType(source, CardType.Land)
            && ObjectCostActivationPolicy.NeedsTheLand(source, game.Self)) return false;

        if (!ability.Costs.Any(cost => cost is ManaCostCost)
            || ActivationLegality.PreviewManaCost(ability, game.Self).CheapestTotal == 0) return true;

        // CR 307.5, 513. An instant-speed look can wait until the end step before our untap.
        return ability.IsSorcerySpeed
            ? ReferenceEquals(game.ActivePlayer, game.Self) && game.CurrentPhase is { } phase && phase.IsMain() && game.Stack.IsEmpty
            : game.CurrentPhase == StepStateType.End && CastJudge.NextTurnIsOurs(game);
    }
}
