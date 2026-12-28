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
    internal static bool HoldsSpell(GameContext game, ICard card, SpellDefinition definition)
    {
        if (definition.Effect is EffectDef.ForbidAttack rule)
            return Worth(game, rule, slot => Candidates(slot)) <= 0;
        return AttachedRule(card) is not null && !Candidates(0).OfType<Permanent>()
            .Any(p => Damage(game, p, later: true) > 0);

        IEnumerable<object> Candidates(int slot) => (uint)slot < definition.TargetRequests.Count
            ? TargetEvaluator.Candidates(definition.TargetRequests[slot].Spec, game, new TargetChooser(game.Self, card, SourceIsSpell: true))
            : [];
    }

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
        if (request.CopyRetarget is not null) return null;
        var cast = game.Stack.BeingCast.LastOrDefault(c => c.Caster == game.Self);
        var aura = cast is not null && AttachedRule(cast.Card) is not null;
        if (!aura && request.Effect is not (null or EffectDef.ForbidAttack)) return null;
        if (!aura && request.Effect is null && cast?.Card is not Card { Definition.Faces: [var face] }) return null;
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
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
        return spell.Effect is EffectDef.Modal modal && Enumerable.Range(0, modal.Modes.Count)
            .Any(i => modal.Modes[i].Effect is EffectDef.ForbidAttack && !HoldsSpell(game, card, spell.OfMode(i)));
    }

    internal static bool HasPotentialPlay(GameContext game)
    {
        foreach (var card in game.Self.Zones.Hand.CardsView)
            if (HasWorthwhileMode(game, card)) return true;
        foreach (var card in game.Self.Zones.Battlefield.CardsView)
            if (card is Permanent { IsPresentOnBattlefield: true, Definition.Faces: [var face] }
                && face.Abilities.Any(ability => ability is ActivatedAbilityDef { Effect: EffectDef.ForbidAttack })) return true;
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
        return OpponentThreat.CanAttackSeat(permanent, game.Self)
            && (later || CombatDeclarationRules.AttackerReason(permanent, controller, effects) is null)
            ? OpponentThreat.AttackDamage(permanent) : 0;
    }
}
