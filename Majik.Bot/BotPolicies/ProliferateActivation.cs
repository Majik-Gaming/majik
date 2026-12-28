using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.BotPolicies;

internal sealed class ProliferateActivation() : ActivationCheck(0, 148)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => !ProliferateActivationPolicy.OnlyProliferates(ability)
            || ProliferateActivationPolicy.WorthActivating(ability, self, game.AllPlayers);
}
