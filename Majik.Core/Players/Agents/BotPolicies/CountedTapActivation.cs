using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Rules;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 701.26: pay for a tap that affects an opponent or an untap that recovers mana.</summary>
internal sealed class CountedTapActivation() : ActivationCheck(211, 211)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        ability is not ActivatedAbility { TargetRequests: [var request], Source: ICard source }
        || !ComparisonCastX.CountsX(request)
        || request.Effect is not (EffectDef.Tap or EffectDef.Untap)
        || TargetXOptions.Candidates(request, game, new TargetChooser(self, source)).OfType<Permanent>()
            .Any(candidate => request.Effect is EffectDef.Tap
                ? SingleTapActivation.Changes(game, candidate) : UntapPaysOff(game, candidate));

    internal static bool UntapPaysOff(GameContext game, Permanent permanent) =>
        permanent.IsTapped && ReferenceEquals(permanent.Controller, game.Self)
        && (!permanent.IsEffectivelyCreature() || !permanent.HasSummoningSickness || Combat.CombatAbilities.HasHaste(permanent))
        && StateChangeTargets.TapHarm(permanent) == 0
        && EffectiveManaAbilities.For(permanent, game.Self.Game?.Services.Effects, game.Self)
            .Any(mana => mana.TapsAsCost && !ActivatedAbilityRestrictions.IsManaAbilityRestricted(mana)
                && mana.ManaGenerated.CheapestTotal > 1 && !ManaAbility.TapsForNothing(mana));
}
