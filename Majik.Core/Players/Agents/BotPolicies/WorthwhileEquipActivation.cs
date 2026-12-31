using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class WorthwhileEquipActivation() : ActivationCheck(85, 146)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility { Source: Cards.Permanent source } attach) return true;
        if (attach.Definition is ActivatedAbilityDef { Effect: EffectDef.AttachSource })
        {
            if (!game.IsOwnMainPhase(self) || !game.CombatStillAhead || attach.UsedSourceAttachmentOnTurn(game.TurnNumber))
                return false;
        }
        else if (attach is not EquipActivatedAbility) return true;
        else if (source.AttachedTo is not null && game.CurrentPhase == StepStateType.PostCombatMain && !game.CombatStillAhead)
            return false;

        return !game.Stack.GetAll().Any(action => action is ActivatedAbility pending && pending.ActivatedFromId == attach.Id)
            && ActivationTargetPreview.Single(attach, game, source.ActiveEffects) is { } prompt
            // Judge the creatures the bot will choose from: not its own one that is sacrificed when it becomes the target.
            && AttachmentWorth.Best(self, source, TargetChoice.Prepare(game, prompt, []).LegalCandidates).Gain > 0;
    }
}
