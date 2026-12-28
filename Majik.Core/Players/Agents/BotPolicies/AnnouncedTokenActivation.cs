using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class AnnouncedTokenActivation() : ActivationCheck(160, 30)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => AnnouncedTokenPolicy.WorthActivating(game, ability);
}
