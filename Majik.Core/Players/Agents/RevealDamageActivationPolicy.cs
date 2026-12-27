using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Values a tap for a shared draw and uncertain damage using only public information.
/// Preserve the source for combat, and leave a card for the next draw step (CR 401.3, 513, 704.5b).</summary>
public static class RevealDamageActivationPolicy
{
    public static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef definition }
            || !ActivatedRevealDamageFamily.Supports(definition)) return null;

        var self = game.Self;
        if (self.Zones.Library.Count < 2 || game.CurrentPhase != StepStateType.End || game.ActivePlayer == self)
            return false;

        return game.AllPlayers.Any(player => player.IsInGame && ContextOpponents.AreOpposed(self, player));
    }
}
