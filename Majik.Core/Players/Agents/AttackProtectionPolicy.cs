using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Value a declaration restriction by the public attacks against this seat that it can still prevent.</summary>
internal static class AttackProtectionPolicy
{
    internal static bool HoldsSpell(GameContext game, ICard card, SpellDefinition definition) =>
        definition.Effect is EffectDef.ForbidAttack rule
            ? WorthSpell(game, card, definition, rule) <= 0
            : AttachedRule(card) is not null && !HasAuraTarget(game, card, definition);

    private static double WorthSpell(GameContext game, ICard card, SpellDefinition spell, EffectDef.ForbidAttack rule) =>
        Worth(game, rule, slot => Candidates(game, card, spell, slot));

    private static bool HasAuraTarget(GameContext game, ICard card, SpellDefinition spell) =>
        Candidates(game, card, spell, 0).OfType<Permanent>().Any(p => Damage(game, p, later: true) > 0);

    private static IEnumerable<object> Candidates(GameContext game, ICard card, SpellDefinition spell, int slot) =>
        (uint)slot < spell.TargetRequests.Count
            ? TargetEvaluator.Candidates(spell.TargetRequests[slot].Spec, game, new TargetChooser(game.Self, card, SourceIsSpell: true))
            : [];

    internal static double Worth(GameContext game, EffectDef.ForbidAttack rule, Func<int, IEnumerable<object>> targets)
    {
        if (rule is { ProtectedPlayer: not null } or { AttackingPlayer: not null }
            || (rule.Attacked & AttackedKinds.Player) == 0) return 0;
        var immediate = game.ActivePlayer != game.Self && game.CurrentPhase == StepStateType.BeginningOfCombat;
        var later = rule.Duration == DurationDef.UntilYourNextTurn || rule.Duration is DurationDef.Conditional;
        if (!immediate && (!later || game.ActivePlayer != game.Self && game.CurrentPhase != StepStateType.End))
            return 0;

        int Value(Permanent permanent) => CounterHolds(rule, permanent) ? Damage(game, permanent, later: !immediate) : 0;
        if (rule.Who is Affected.Target aim) return targets(aim.Slot).OfType<Permanent>().Select(Value).DefaultIfEmpty(0).Max();
        if (rule.Who is not Affected.Each group) return 0;
        var total = 0;
        foreach (var player in game.AllPlayers)
            foreach (var card in player.Zones.Battlefield.CardsView)
                if (card is Permanent permanent && group.Includes(permanent, game.Self)) total += Value(permanent);
        return total;
    }

    internal static bool WorthActivating(GameContext game, ActivatedAbility ability, ActivatedAbilityDef frame, EffectDef.ForbidAttack rule) =>
        Worth(game, rule, slot => (uint)slot < frame.Targets.Count
            ? TargetEvaluator.Candidates(frame.Targets[slot], game, new TargetChooser(game.Self, (ICard)ability.Source))
            : []) > 0;

    internal static IReadOnlyList<object>? ChooseTarget(GameContext game, TargetRequest request)
    {
        if (request.CopyRetarget is not null || request.Effect is not (null or EffectDef.ForbidAttack)) return null;
        var cast = game.Stack.BeingCast.LastOrDefault(c => c.Caster == game.Self);
        var aura = cast is not null && AttachedRule(cast.Card) is not null;
        if (!aura && request.Effect is null && cast?.Card is not Card { Definition.Faces: [var face] }) return null;
        var (effect, slot) = aura ? (null, 0) : TargetEffect.PlayerInstruction(game, request);
        if (!aura && (effect is not EffectDef.ForbidAttack { Who: Affected.Target target } || target.Slot != slot)) return null;

        Permanent? best = null;
        var maximum = 0;
        foreach (var candidate in request.LegalCandidates.OfType<Permanent>())
        {
            if (effect is EffectDef.ForbidAttack ban && !CounterHolds(ban, candidate)) continue;
            var damage = Damage(game, candidate, later: aura || game.CurrentPhase != StepStateType.BeginningOfCombat);
            if (damage > maximum)
                (maximum, best) = (damage, candidate);
        }
        return best is null ? null : [best];
    }

    internal static bool HasWorthwhileMode(GameContext game, ICard card)
    {
        if (card is not Card { Definition.Faces: [var face] } || face.Spell?.Effect is not
            (EffectDef.ForbidAttack or EffectDef.Modal)) return false;
        if (game.SpellDefinitions?.Invoke(card, game.Self) is not { } spell) return false;
        if (spell.Effect is EffectDef.ForbidAttack) return !HoldsSpell(game, card, spell);
        if (spell.Effect is not EffectDef.Modal modal) return false;
        for (var i = 0; i < modal.Modes.Count; i++)
            if (modal.Modes[i].Effect is EffectDef.ForbidAttack && !HoldsSpell(game, card, spell.OfMode(i))) return true;
        return false;
    }

    internal static bool HasPotentialPlay(GameContext game)
    {
        var hand = game.Self.Zones.Hand.CardsView;
        for (var i = 0; i < hand.Count; i++)
            if (HasWorthwhileMode(game, hand[i])) return true;
        var battlefield = game.Self.Zones.Battlefield.CardsView;
        for (var i = 0; i < battlefield.Count; i++)
        {
            if (battlefield[i] is not Permanent { IsPresentOnBattlefield: true, Definition.Faces: [var face] }) continue;
            for (var j = 0; j < face.Abilities.Count; j++)
                if (face.Abilities[j] is ActivatedAbilityDef { Effect: EffectDef.ForbidAttack }) return true;
        }
        return false;
    }

    internal static RuleChange.ForbidsAttack? AttachedRule(ICard card)
    {
        if (card is not Card { Definition.Faces: [var face] } || !CurrentCharacteristics.HasSubtype(card, CardSubtype.Aura)) return null;
        foreach (var ability in face.Abilities)
            if (ability is RuleEffects.StaticAttackRule { Definition:
                { Affects: AttachedToSelector, Parts: [LayerPart.Rule { Change: RuleChange.ForbidsAttack { Protects: AttackProtection.You } rule }] } }
                && (rule.Attacked & AttackedKinds.Player) != 0) return rule;
        return null;
    }

    private static bool CounterHolds(EffectDef.ForbidAttack rule, Permanent creature) =>
        rule.Duration is not DurationDef.Conditional duration || duration.Conditions.All(term =>
            term is { Object: DurationObject.Affected, State: DurationState.HasCounter, Counter: { } counter }
            && creature.Counters.Count(counter) > 0);

    private static int Damage(GameContext game, Permanent permanent, bool later)
    {
        if (permanent.Controller is not { } controller || controller == game.Self || !controller.IsInGame
            || game.Self.Game?.AreOpponents(game.Self.Id, controller.Id) == false
            || !later && controller != game.ActivePlayer) return 0;
        var effects = game.Self.Game?.Services.Effects;
        return OpponentThreat.CanAttackSeat(permanent, game.Self, afterCleanup: later)
            && (later || CombatDeclarationRules.AttackerReason(permanent, controller, effects) is null)
            ? OpponentThreat.AttackDamage(permanent) : 0;
    }
}
