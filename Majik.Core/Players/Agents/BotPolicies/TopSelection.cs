using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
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

    // Before the look, only counts are public. A paid look waits until the next untap is ours (CR 513).
    internal static int Gain(GameContext game, EffectDef.LookAndTakeToHand look) =>
        game.Self.Zones.Library.Count > (look.Reveals ? look.Count : 1)
            ? CreatureSacrificeActivationPolicy.PointsPerCard : 0;

    internal static bool Allows(GameContext game, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.LookAndTakeToHand look } })
            return true;
        if (Gain(game, look) == 0) return false;
        if (ability.Costs.Any(cost => cost is ManaCostCost)
            && ActivationLegality.PreviewManaCost(ability, game.Self).CheapestTotal > 0)
            return game.CurrentPhase == StepStateType.End && CastJudge.NextTurnIsOurs(game);
        return true;
    }
}
