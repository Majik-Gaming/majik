using Majik.Bot.Search;
using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.BotPolicies;

internal sealed class NewBearerActivation() : ActivationCheck(0, 145)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
        => ability is EquipActivatedAbility || ability is not ActivatedAbility { AttachesSourceToTarget: true } attaching
            || attaching.Definition is ActivatedAbilityDef { Effect: EffectDef.AttachSource }
            || !LegalActionEnumerator.AimsAtTheCurrentBearer(attaching, game);
}
