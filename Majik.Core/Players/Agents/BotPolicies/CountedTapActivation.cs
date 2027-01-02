using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Game.Casting;
using Majik.Core.Rules;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 701.26: pay for a tap in time to stop an opponent, or for an untap that recovers mana. A payable X of at least
/// 1 must reach such a permanent.</summary>
internal sealed class CountedTapActivation() : ActivationCheck(211, 211)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        ability is not ActivatedAbility { TargetRequests: [var request], Source: ICard }
        || !ComparisonCastX.CountsX(request)
        || request.Effect is not (EffectDef.Tap or EffectDef.Untap)
        || ActivationTargetPreview.Single((ActivatedAbility)ability, game, self.Game?.Services.Effects)!
            .LegalCandidates.OfType<Permanent>().Any(candidate => request.Effect is EffectDef.Tap
                ? SingleTapActivation.Changes(game, candidate) && InTime(game, candidate) : UntapPaysOff(game, candidate));

    /// <summary>Whether a tap of an opponent's permanent, or "can't block", still stops something this turn: a blocker of an
    /// attack the bot can make (CR 509.1a), an attacker (CR 508.1a), or the mana and abilities of the player whose turn
    /// begins. What its controller untaps before using it again is no gain (CR 502.3).</summary>
    internal static bool InTime(GameContext game, Permanent aim)
    {
        var effects = game.Self.Game?.Services.Effects;
        if (!ReferenceEquals(game.ActivePlayer, game.Self))
            return ReferenceEquals(aim.Controller, game.ActivePlayer)
                && (game.CurrentPhase is StepStateType.Upkeep or StepStateType.Draw or StepStateType.PreCombatMain
                    || game.CurrentPhase == StepStateType.BeginningOfCombat && aim.IsEffectivelyCreature())
                && (!aim.IsEffectivelyCreature()
                    || CombatDeclarationRules.AttackerReason(aim, game.ActivePlayer, effects) is null);
        if (!aim.IsEffectivelyCreature()) return false;
        if (game.CurrentPhase == StepStateType.DeclareAttackers) return game.Combat?.Attacks.Count > 0;
        if (!game.CanPrepareForCombat) return false;
        var mine = game.Self.Zones.Battlefield.CardsView;
        for (var i = 0; i < mine.Count; i++)
            if (mine[i] is Permanent attacker && CombatDeclarationRules.AttackerReason(attacker, game.Self, effects) is null) return true;
        return false;
    }

    internal static bool UntapPaysOff(GameContext game, Permanent permanent) =>
        permanent.IsTapped && ReferenceEquals(permanent.Controller, game.Self)
        && (!permanent.IsEffectivelyCreature() || !permanent.HasSummoningSickness || Combat.CombatAbilities.HasHaste(permanent))
        && StateChangeTargets.TapHarm(permanent) == 0
        && EffectiveManaAbilities.For(permanent, game.Self.Game?.Services.Effects, game.Self)
            .Any(mana => mana.TapsAsCost && !ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana)
                && mana.ManaGenerated.CheapestTotal > 1 && !ManaAbility.TapsForNothing(mana));
}
