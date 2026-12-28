using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.BotPolicies;

internal sealed class NextCastCopyActivation() : ActivationCheck(0, 20)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => !SpellCopyPolicy.IsNextCastCopyActivation(ability) || CastJudge.WorthActivatingNextCastCopy(ability, game);
}
