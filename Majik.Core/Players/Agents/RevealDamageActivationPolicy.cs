using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Values a tap for a shared draw and uncertain damage using only public information.
/// The source is kept for combat until the end step before the bot's own turn, where it untaps next (CR 502.3, 513), and a
/// card is left for the next draw step (CR 401.3, 704.5b).</summary>
public static class RevealDamageActivationPolicy
{
    public static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef definition }
            || !RevealTopDamageActivation.Matches(definition)) return null;

        var self = game.Self;
        if (self.Zones.Library.Count < 2 || !ObjectCostActivationPolicy.BeforeOwnTurn(self, game)) return false;

        // A loop, not a lambda: its closure would be allocated for every ability asked about, before the test above.
        foreach (var player in game.AllPlayers)
            if (player.IsInGame && ContextOpponents.AreOpposed(self, player)) return true;
        return false;
    }
}
