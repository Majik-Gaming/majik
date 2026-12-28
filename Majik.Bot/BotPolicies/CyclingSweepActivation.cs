using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.BotPolicies;

internal sealed class CyclingSweepActivation() : ActivationCheck(0, 100)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => !GroupRemovalPolicy.IsCyclingSweep(ability) || GroupRemovalPolicy.WorthActivating(ability, game);
}
