using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.BotPolicies;

internal sealed class ClientAnnouncedXActivation() : ActivationCheck(0, 40)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ability is not ActivatedAbility sized || XCastRule.WorthGroupActivation(game, self, sized);
}
