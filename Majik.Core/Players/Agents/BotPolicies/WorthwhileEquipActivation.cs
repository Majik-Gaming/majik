using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Game.Activating;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class WorthwhileEquipActivation() : ActivationCheck(85, 146)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        ability is not EquipActivatedAbility { Source: Cards.Permanent source } equip
        || ActivationTargetPreview.Single(equip, game, source.ActiveEffects) is { } prompt
            && AttachmentWorth.Best(game, self, source, prompt.LegalCandidates).Gain > 0;
}
