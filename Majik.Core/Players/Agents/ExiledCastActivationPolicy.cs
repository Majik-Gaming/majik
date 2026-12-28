using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Spend mana on a resolving exile and cast after combat or at the opponent's end step.
    /// Only public counts inform the activation (CR 401.2–3).</summary>
public static class ExiledCastActivationPolicy
{
    public static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility { Definition: ActivatedAbilityDef
            { Effect: EffectDef.ExileOpponentLibraryAndCastSpell effect }, Source: Card source }) return null;

        var self = game.Self;
        var window = game.ActivePlayer == self ? StepStateType.PostCombatMain : StepStateType.End;
        if (game.CurrentPhase != window || !game.Opponents.Any(opponent => opponent.Zones.Library.Count > 0))
            return false;

        var resolution = ResolutionContext.For(self, agent: null, game, chosenTargets: null,
            source: source as Permanent, sourceCard: source);
        return effect.Count.Evaluate(new EffectContext(resolution, source)) > 0;
    }
}
