using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Spend spare mana on a draw and land entry, keeping untapped sources available until an opponent's end step.</summary>
public static class DrawThenHandEntryActivationPolicy
{
    public static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions } frame,
            } || !ActivatedDrawThenHandEntryFamily.Matches(frame)) return null;

        var self = game.Self;
        return self.Zones.Library.Count > 1
            && (game.CurrentPhase == StepStateType.End && game.ActivePlayer != self
                || ability.Costs[0] is ManaCostCost mana && mana.CanPay(self));
    }
}
