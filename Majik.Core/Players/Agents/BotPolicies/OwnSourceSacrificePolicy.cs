using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Primitives;
using Majik.Core.Spells;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Judge mandatory self-sacrifice from its typed event and the public board (CR 603.8, 701.21a).</summary>
internal sealed class HoldOwnSourceSacrificeCast() : CastHold(96, 96)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        HoldsCast(cast.Game, cast.Card, cast.Definition)
        || OnlyTargetsOwnFragileCreature(cast.Game, cast.Card, cast.Definition);

    internal static bool HoldsCast(GameContext game, ICard card, SpellDefinition? definition)
    {
        var you = game.Self;
        var entrant = IsPermanentSpell(card) ? card as Permanent : null;
        CharacteristicsView? afterEntry = null;
        var abilities = card.Abilities;

        if (entrant is not null)
            for (var i = 0; i < abilities.Count; i++)
            {
                if (abilities[i] is not TriggeredAbility { Definition: { Optional: false, Effect: var effect, When: var when, If: var condition } }
                    || effect is not (EffectDef.SacrificeSource or EffectDef.ReturnSelfToOwnersHand)) continue;
                if (when is TriggerDef.ControlState state && HoldsAfterEntry(state.Condition, entrant)) return true;
                if (condition is not null && !HoldsAfterEntry(condition, entrant)) continue;
                if (when is TriggerDef.YourStep { Step: StepStateType.Upkeep } && condition is not null
                    && (game.ActivePlayer != you || !game.CanPrepareForCombat || !CombatAbilities.HasHaste(entrant)))
                    return true;
                if (when is TriggerDef.EachPlayerStep { Step: StepStateType.End }
                    && (game.ActivePlayer != you || !game.CanPrepareForCombat || !CombatAbilities.HasHaste(entrant)))
                    return true;
            }

        var lost = 0;
        var battlefield = you.Zones.Battlefield.CardsView;
        for (var i = 0; i < battlefield.Count; i++)
            if (battlefield[i] is Permanent { IsPresentOnBattlefield: true } source && IsLostTo(source)
                && SacrificeChoice.CanSacrifice(you, source, default))
                lost += Math.Max(0, SacrificeTradePolicy.CostOfGivingUp(source));
        if (lost == 0) return false;
        return entrant is null
            ? !RemovalPaysForLoss(game, card, definition ?? game.SpellDefinitions?.Invoke(card, you), lost)
            : lost >= SacrificeTradePolicy.CostOfGivingUp(entrant);

        bool IsLostTo(Permanent source)
        {
            var held = source.Abilities;
            for (var i = 0; i < held.Count; i++)
                if (held[i] is TriggeredAbility { Definition: { Optional: false, If: null, Effect: EffectDef.SacrificeSource, When: var when } }
                    && (when is TriggerDef.SpellCast { Who: TriggerPlayer.You } cast
                            && (cast.Spell is null || Triggers.CastMatches(card, cast.Spell))
                        || entrant is not null && when is TriggerDef.ControlState state
                            && !state.Condition.Holds(source, you) && HoldsAfterEntry(state.Condition, source)))
                    return true;
            return false;
        }

        bool HoldsAfterEntry(ConditionDef condition, Permanent source)
        {
            if (condition is not (ConditionDef.YouControl or ConditionDef.YouControlNone)
                || you.Game is not { } live || entrant is null) return condition.Holds(source, you);
            afterEntry ??= LegacyBoard.CaptureAfter(live, new ZoneMoveIntent(entrant, entrant.Zone, ZoneType.Battlefield, you)).Compute();
            var filter = condition is ConditionDef.YouControl some ? some.Filter : ((ConditionDef.YouControlNone)condition).Filter;
            var scope = new EffectScope(afterEntry, source.Ref, you.Ref);
            // The entry-layer view distinguishes incumbents from the entrant (CR 614.12).
            // The forecast asks what the controller has once the entrant is on the battlefield.
            foreach (var index in afterEntry.Board.IndexesIn(ZoneType.Battlefield))
            {
                var candidate = afterEntry.Board.Objects[index];
                var now = afterEntry.Row(index);
                if (now.Controller == you.Ref && filter.Matches(scope, candidate, now))
                    return condition is ConditionDef.YouControl;
            }
            return condition is ConditionDef.YouControlNone;
        }
    }

    private static bool IsPermanentSpell(ICard card) =>
        !CurrentCharacteristics.HasType(card, CardType.Instant) && !CurrentCharacteristics.HasType(card, CardType.Sorcery);

    private static bool RemovalPaysForLoss(GameContext game, ICard card, SpellDefinition? definition, int lost)
    {
        if (definition is not { TargetRequests: [var request] }) return false;
        var you = game.Self;
        var effect = TargetEffect.OfSpell(card, request with { Effect = definition.Effect }, 0, 1);
        if (effect.Polarity != TargetPolarity.Harmful) return false;
        foreach (var candidate in TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(you, card, SourceIsSpell: true)))
        {
            if (candidate is Player enemy && ContextOpponents.AreOpposed(you, enemy)
                && OpponentThreat.TakesTheLastLife(enemy, effect.Damage)) return true;
            if (effect.Counters && candidate is ISpell { Card: Permanent body, Controller: { } caster } && ContextOpponents.AreOpposed(you, caster)
                && SacrificeTradePolicy.CostOfGivingUp(body) >= lost) return true;
            if (candidate is Permanent { Controller: { } owner } target && ContextOpponents.AreOpposed(you, owner)
                && SacrificeTradePolicy.CostOfGivingUp(target) >= lost
                && (effect.Destroys && !CombatAbilities.HasIndestructible(target)
                    || definition.Effect is EffectDef.Exile
                    || effect.Damage > 0 && TargetedDamageActivationPolicy.Fells(target, effect.Damage, deathtouch: false)
                    || effect.Shrink > 0 && target.IsEffectivelyCreature() && effect.Shrink >= target.GetEffectiveToughness()))
                return true;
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
            if (!IsRuinous(game, candidate, source, spell)) return false;
            seen = true;
        }
        return seen;
    }

    // The aim costs the asker their own object or their last life, or wastes the damage on a creature it pumps first.
    private static bool IsRuinous(GameContext game, object candidate, ICard? source, bool spell)
    {
        if (candidate is Permanent own && own.Controller == game.Self && SacrificeOnTarget(own, spell)) return true;
        var price = AimForecast.Of(game, candidate, spell ? source : null);
        // The damage of an unread spell is taken to be what a pump would save the creature from.
        var damage = price.Toughness > 0 && candidate is Permanent pumped && source is not null
            && game.SpellDefinitions?.Invoke(source, game.Self) is { TargetRequests: [var aim], Effect: var effect }
                ? TargetEffect.OfSpell(source, aim with { Effect = effect }, 0, 1).Damage : 0;
        return AimForecast.Ruins(game, candidate, price, damage);
    }

    internal static bool SacrificeOnTarget(Permanent source, bool spell) =>
        source.Abilities.Any(ability => ability is TriggeredAbility { Definition: { Optional: false, If: null,
            Effect: EffectDef.SacrificeSource { AtEndOfCombat: false },
            When: TriggerDef.BecomesTarget { PrintedReference: not null, Who: TriggerPlayer.APlayer, FirstEachTurn: false } target } }
            && (spell || !target.SpellOnly))
        && SacrificeChoice.CanSacrifice(source.Controller, source, default);

    internal static bool IsSpellTarget(GameContext game, TargetRequest request) =>
        request.SourceIsSpell ?? game.Stack.BeingCast.Any(cast => cast.Caster == game.Self);

    internal static TargetRequest AvoidOwnFragileTargets(GameContext game, TargetRequest request)
    {
        if (request.CopyRetarget is not null || request.LegalCandidates.Count == 0) return request;
        var self = game.Self;
        var spell = IsSpellTarget(game, request);
        var card = AimForecast.SpellBeingAimed(game, request);
        bool Safe(object candidate) => candidate is Permanent own && own.Controller == self && SacrificeOnTarget(own, spell)
            ? false : !AimForecast.Ruins(game, candidate, AimForecast.Of(game, candidate, card), request.FixedDamageForecast ?? 0);
        if (request.LegalCandidates.All(Safe)) return request;
        var safe = request.LegalCandidates.Where(Safe).ToArray();
        return safe.Length >= request.MinTargets ? request.WithCandidates(safe) : request;
    }
}

internal sealed class HoldOwnFragileTargetActivation() : ActivationCheck(248, 148)
{
    internal override bool Allows(GameContext game, Player self, IActivatedAbility ability) =>
        ability is not ActivatedAbility { Source: ICard source, TargetRequests: [var request] }
        || !HoldOwnSourceSacrificeCast.SoleRequiredAimIsFragile(game, source, request, spell: false);
}

internal static class OwnSourceSacrificeTargets
{
    internal static bool Removes(GameContext game, TargetRequest request, object candidate, TargetEffect effect)
    {
        if (request.CopyRetarget is not null || candidate is not Permanent { Controller: { } controller } permanent
            || !ContextOpponents.AreOpposed(game.Self, controller)) return false;
        var spell = HoldOwnSourceSacrificeCast.IsSpellTarget(game, request);
        var card = AimForecast.SpellBeingAimed(game, request);
        if (!HoldOwnSourceSacrificeCast.SacrificeOnTarget(permanent, spell)
            && !AimForecast.Of(game, permanent, card).Loses) return false;
        // A pump removes an opposing creature this way where every own one would be lost to it too.
        return effect.Polarity == TargetPolarity.Harmful
            || effect.Polarity == TargetPolarity.Beneficial
                && !request.LegalCandidates.Any(target => target is Permanent { Controller: var owner } own
                    && owner == game.Self && !AimForecast.Of(game, own, card).Loses);
    }
}
