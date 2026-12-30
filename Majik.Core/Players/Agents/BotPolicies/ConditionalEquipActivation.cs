using Majik.Core.Abilities;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class ConditionalEquipActivation() : ActivationCheck(245, 146)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ability is not EquipActivatedAbility equip || StaticBearerPolicy.WorthEquipping(game, equip);
}
