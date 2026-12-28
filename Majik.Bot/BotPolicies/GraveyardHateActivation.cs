using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.BotPolicies;

internal sealed class GraveyardHateActivation() : ActivationCheck(0, 190)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => GraveyardHateActivationPolicy.WorthActivating(ability, self, game.AllPlayers, game.Stack);
}
