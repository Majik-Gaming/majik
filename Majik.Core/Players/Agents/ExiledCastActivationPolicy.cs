using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Spend mana on a resolving exile and cast after combat or at the opponent's end step.
/// Only public counts inform the activation (CR 401.2–3).</summary>
public static class ExiledCastActivationPolicy
{
    public static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef
            { Effect: EffectDef.ExileOpponentLibraryAndCastSpell effect } frame, Source: Card source }) return null;

        var self = game.Self;
        var inWindow = game.ActivePlayer == self
            ? game.CurrentPhase == StepStateType.PostCombatMain
            : game.CurrentPhase == StepStateType.End && ContextOpponents.AreOpposed(self, game.ActivePlayer);
        if (!inWindow || !TargetEvaluator.Candidates(frame.Targets[effect.TargetSlot], game, new TargetChooser(self, source))
                .Any(HasLibrary))
            return false;

        var resolution = ResolutionContext.For(self, agent: null, game, chosenTargets: null,
            source: source as Permanent, sourceCard: source);
        return effect.Count.Evaluate(new EffectContext(resolution, source)) > 0;
    }

    /// <summary>Leave out a player with no library while another one can be named: the activation would exile nothing.</summary>
    public static TargetRequest Constrain(TargetRequest request)
    {
        if (request.Effect is not EffectDef.ExileOpponentLibraryAndCastSpell) return request;
        var kept = request.LegalCandidates.Where(HasLibrary).ToList();
        return kept.Count == request.LegalCandidates.Count || kept.Count < request.MinTargets
            ? request : request.WithCandidates(kept);
    }

    private static bool HasLibrary(object candidate) => candidate is Player { Zones.Library.Count: > 0 };
}
