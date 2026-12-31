using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>"Tap target permanent" before it can change an attack or a block (CR 508.1a, 509.1a): an opponent's untapped
/// permanent, not one that another activation on the stack taps already.</summary>
internal sealed class SingleTapActivation() : ActivationCheck(242)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability)
    {
        if (ability is not ActivatedAbility
            {
                Source: Permanent source,
                Definition: ActivatedAbilityDef { Effect: EffectDef.Tap { Who: Affected.Target { JoinedSource: null } }, Targets: [var target] } frame,
            }) return true;
        var ownTurn = game.ActivePlayer == self;
        // Too late: attackers and blockers are declared, or the creature untaps before it matters.
        if (ownTurn ? !game.CanPrepareForCombat : game.CurrentPhase is StepStateType.DeclareAttackers or StepStateType.DeclareBlockers
                or StepStateType.CombatDamage or StepStateType.EndOfCombat or StepStateType.PostCombatMain) return false;
        var sparesAnAttacker = !ownTurn || !source.IsEffectivelyCreature() || !StaticBearerPolicy.CanAttack(source)
            || !frame.Costs.Any(static cost => cost is CostDef.TapSelf);
        foreach (var candidate in TargetEvaluator.Candidates(target, game, new TargetChooser(self, source)))
            if (candidate is Permanent aim && Changes(game, aim) && (!ownTurn || aim.IsEffectivelyCreature())
                && (sparesAnAttacker || OthersGetThrough(self, source, aim.Controller!))) return true;
        return false;
    }

    /// <summary>Whether tapping <paramref name="aim"/> does something to an opponent (CR 701.26a).</summary>
    internal static bool Changes(GameContext game, Permanent aim)
    {
        if (aim.IsTapped || aim.Controller is not { } controller || !ContextOpponents.AreOpposed(game.Self, controller)) return false;
        foreach (var entry in game.Stack.ObjectsTopFirst)
            if (entry is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.Tap } } pending
                && pending.Targets.Any(target => ReferenceEquals(target is Target { TargetObject: { } chosen } ? chosen : target, aim)))
                return false;
        return true;
    }

    // A creature that taps for this doesn't attack: the others must be more than the blockers that stay.
    private static bool OthersGetThrough(Player self, Permanent source, Player defender)
    {
        var attackers = self.Zones.Battlefield.CardsView.OfType<Permanent>().Count(other => other != source && !other.IsTapped
            && StaticBearerPolicy.CanAttack(other) && (!other.HasSummoningSickness || CombatAbilities.HasHaste(other)));
        var blockers = defender.Zones.Battlefield.CardsView.OfType<Permanent>().Count(p => p.IsEffectivelyCreature() && !p.IsTapped);
        return attackers > blockers - 1;
    }
}
