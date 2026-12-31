using Majik.Core.Abilities;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class WorthwhileEquipActivation() : ActivationCheck(85, 146)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        ability is not EquipActivatedAbility { Source: Cards.Permanent source } equip
        || (source.AttachedTo is null || game.CurrentPhase != StepStateType.PostCombatMain || game.CombatStillAhead)
            && !game.Stack.GetAll().Any(action => action is ActivatedAbility pending && pending.ActivatedFromId == equip.Id)
            && ActivationTargetPreview.Single(equip, game, source.ActiveEffects) is { } prompt
            // Judge the creatures the bot will choose from: not its own one that is sacrificed when it becomes the target.
            && AttachmentWorth.Best(self, source, TargetChoice.Prepare(game, prompt, []).LegalCandidates).Gain > 0;
}
