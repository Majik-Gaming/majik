using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Judge mandatory self-sacrifice from its typed event and the public board (CR 603.8, 701.21a).</summary>
internal sealed class HoldOwnSourceSacrificeCast() : CastHold(96, 96)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        HoldsPermanent(cast.Game, cast.Card) || OnlyTargetsOwnFragileCreature(cast.Game, cast.Card, cast.Definition);

    internal static bool HoldsPermanent(GameContext game, ICard card)
    {
        if (card is not Permanent permanent) return false;
        foreach (var ability in card.Abilities)
        {
            if (ability is not TriggeredAbility { Definition: { Optional: false, If: null,
                Effect: var effect, When: var when } }) continue;
            if (effect is EffectDef.SacrificeSource && when is TriggerDef.ControlState state
                && state.Condition.Holds(permanent, game.Self)) return true;
            if (effect is not (EffectDef.SacrificeSource or EffectDef.ReturnSelfToOwnersHand)) continue;
            if (when is TriggerDef.EachPlayerStep { Step: StepStateType.End }
                && (game.ActivePlayer != game.Self || !game.CanPrepareForCombat || !CombatAbilities.HasHaste(permanent)))
                return true;
        }

        foreach (var held in game.Self.Zones.Battlefield.CardsView)
        {
            if (held is not Permanent source) continue;
            foreach (var ability in source.Abilities)
                if (ability is TriggeredAbility { Definition: { Optional: false, If: null,
                    Effect: EffectDef.SacrificeSource, When: TriggerDef.SpellCast { Who: TriggerPlayer.You } cast } }
                    && (cast.Spell is null || Triggers.CastMatches(card, cast.Spell))
                    && SacrificeChoice.CanSacrifice(game.Self, source, default)
                    && SacrificeTradePolicy.CostOfGivingUp(source) > SacrificeTradePolicy.CostOfGivingUp(permanent)) return true;
        }
        return false;
    }

    private static bool OnlyTargetsOwnFragileCreature(GameContext game, ICard card, SpellDefinition? definition) =>
        definition is { TargetRequests: [var request] } && SoleRequiredAimIsFragile(game, card, request, spell: true);

    internal static bool SoleRequiredAimIsFragile(GameContext game, ICard source, TargetRequest request, bool spell)
    {
        if (request.MinTargets != 1) return false;
        var candidates = TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(game.Self, source, SourceIsSpell: spell));
        var seen = false;
        foreach (var candidate in candidates)
        {
            if (candidate is not Permanent p || p.Controller != game.Self || !SacrificeOnTarget(p, spell)) return false;
            seen = true;
        }
        return seen;
    }

    internal static bool SacrificeOnTarget(Permanent source, bool spell) =>
        source.Abilities.Any(ability => ability is TriggeredAbility { Definition: { Optional: false, If: null,
            Effect: EffectDef.SacrificeSource { AtEndOfCombat: false },
            When: TriggerDef.BecomesTarget { PrintedReference: not null, Who: TriggerPlayer.APlayer, FirstEachTurn: false } target } }
            && (spell || !target.SpellOnly))
        && SacrificeChoice.CanSacrifice(source.Controller, source, default);

    internal static TargetRequest AvoidOwnFragileTargets(GameContext game, TargetRequest request)
    {
        if (request.CopyRetarget is not null || request.LegalCandidates.Count == 0) return request;
        var self = game.Self;
        var spell = game.Stack.BeingCast.Any(cast => cast.Caster == self);
        bool Safe(object candidate) => candidate is not Permanent p || p.Controller != self || !SacrificeOnTarget(p, spell);
        if (request.LegalCandidates.All(Safe)) return request;
        var safe = request.LegalCandidates.Where(Safe).ToArray();
        return safe.Length >= request.MinTargets ? request.WithCandidates(safe) : request;
    }
}

internal sealed class HoldOwnFragileTargetActivation() : ActivationCheck(245, 146)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        ability is not ActivatedAbility { Source: ICard source, TargetRequests: [var request] }
        || !HoldOwnSourceSacrificeCast.SoleRequiredAimIsFragile(game, source, request, spell: false);
}

internal static class OwnSourceSacrificeTargets
{
    internal static bool Removes(GameContext game, TargetRequest request, object candidate, TargetEffect effect) =>
        request.CopyRetarget is null
        && candidate is Permanent { Controller: { } controller } permanent
        && ContextOpponents.AreOpposed(game.Self, controller)
        && (effect.Polarity == TargetPolarity.Harmful
            || effect.Polarity == TargetPolarity.Beneficial
                && !request.LegalCandidates.Any(target => target is Permanent { Controller: var owner } && owner == game.Self))
        && HoldOwnSourceSacrificeCast.SacrificeOnTarget(permanent, game.Stack.LatestCastBy(game.Self) is not null);
}
