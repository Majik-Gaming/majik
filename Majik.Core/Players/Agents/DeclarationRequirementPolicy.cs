using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Effects;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Act on a declaration before it happens when the public board offers a favorable fight.</summary>
internal static class DeclarationRequirementPolicy
{
    internal static bool HasPotentialPlay(GameContext game)
    {
        var self = game.Self;
        if (game.ActivePlayer == self) return false;
        var hand = self.Zones.Hand.CardsView;
        for (var i = 0; i < hand.Count; i++)
            if (hand[i] is Card { Definition.Faces: [var face] } card
                && face.Spell?.Effect is EffectDef.RestrictCombat { Requirement.Action: DeclarationAction.Attack }
                && game.SpellDefinitions?.Invoke(card, self) is { Effect: EffectDef.RestrictCombat rule } spell
                && Worth(game, card, rule, spell.TargetRequests, spell: true)) return true;

        var battlefield = self.Zones.Battlefield.CardsView;
        for (var i = 0; i < battlefield.Count; i++)
        {
            var card = battlefield[i];
            var abilities = card.Abilities;
            for (var j = 0; j < abilities.Count; j++)
                if (abilities[j] is ActivatedAbility
                    { Definition: ActivatedAbilityDef { Effect: EffectDef.RestrictCombat { Requirement.Action: DeclarationAction.Attack } rule } } activation
                    && Worth(game, card, rule, activation.TargetRequests, spell: false)) return true;
        }
        return false;
    }

    internal static bool Worth(GameContext game, ICard source, EffectDef.RestrictCombat effect,
        IReadOnlyList<TargetRequest> requests, bool spell)
    {
        var rule = effect.Requirement!;
        if (rule.Action == DeclarationAction.Attack && game.CurrentPhase != StepStateType.BeginningOfCombat
            || rule.Action != DeclarationAction.Attack && game.CurrentPhase is not (StepStateType.PreCombatMain or StepStateType.DeclareAttackers))
            return false;
        if (game.Self.Game is not { } live) return false;
        var effects = live.Services.Effects;
        var subjects = Read(effect.Who);
        if (rule.Action == DeclarationAction.Attack)
            return subjects.Any(creature => AttackWorth(game, creature, rule.Player) > 0);

        var combat = game.Combat;
        if (combat is { BlockersDeclared: true } || game.ActivePlayer != game.Self) return false;
        var pairs = rule.Action == DeclarationAction.Block
            ? from attacker in Read(rule.Opposite!) from blocker in subjects select (attacker, blocker)
            : from attacker in subjects
              from defender in game.AllPlayers
              from blocker in CombatDeclarationRules.EligibleBlockers(defender, effects)
              where rule.Eligible is null || LiveDefinition.Matches(rule.Eligible, new LiveScope(source as Permanent, game.Self, effects), blocker)
              select (attacker, blocker);
        return pairs.Any(pair => PairWorth(game, pair.attacker, pair.blocker) > 0);

        IEnumerable<Permanent> Read(Affected who)
        {
            if (who is Affected.Target target && target.Slot < requests.Count)
                return TargetEvaluator.Candidates(requests[target.Slot].Spec, game,
                    new TargetChooser(game.Self, source, SourceIsSpell: spell)).OfType<Permanent>();
            if (who is not Affected.Each group) return who.FromSource(source) is { } permanent ? [permanent] : [];
            if (rule.GroupController is { } controller && controller.Slot < requests.Count)
                return TargetEvaluator.Candidates(requests[controller.Slot].Spec, game, new TargetChooser(game.Self, source, SourceIsSpell: spell))
                    .OfType<Player>().SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>()
                        .Where(creature => group.Includes(creature, seat)));
            return game.AllPlayers.SelectMany(seat => seat.Zones.Battlefield.CardsView)
                .OfType<Permanent>().Where(creature => group.Includes(creature, game.Self));
        }
    }

    internal static int PairWorth(GameContext game, Permanent attacker, Permanent blocker)
    {
        if (game.Self.Game is not { } live || game.ActivePlayer != game.Self || attacker.Controller != game.Self
            || blocker.Controller is not { } defender || game.Combat is { BlockersDeclared: true }
            || game.CurrentPhase is not (StepStateType.PreCombatMain or StepStateType.DeclareAttackers)
            || !live.AreOpponents(game.Self.Id, defender.Id) || !WinsFight(attacker, blocker)) return 0;
        var effects = live.Services.Effects;
        var costs = live.Services.AttackRestrictions;
        if (game.CurrentPhase == StepStateType.PreCombatMain)
        {
            var eligible = CombatDeclarationRules.EligibleAttackers(game.Self, game.AllPlayers, effects);
            var attacks = new AttackRequest(game.Self, eligible, game.AllPlayers, effects, costs);
            var plan = attacks.Repair(new CombatPlan([new(attacker, defender)]));
            if (attacks.CostOf(plan) is not null || !plan.Attackers.Any(attack =>
                    attack.Attacker == attacker && attack.DefendingPlayerOrPlaneswalker == defender)) return 0;
        }
        else if (game.Combat?.AttackOf(attacker)?.Target.DefendingPlayer != defender.Id) return 0;
        var blocks = new BlockRequest(defender, [attacker], [blocker], effects, costs);
        return blocks.RequirementsToObey == 0 && FreeBlock(blocks, blocker, attacker)
            ? SacrificeTradePolicy.Value(blocker) : 0;
    }

    internal static int AttackWorth(GameContext game, Permanent creature, AttackPlayer? directed)
    {
        if (game.CurrentPhase != StepStateType.BeginningOfCombat || game.Self.Game is not { } live
            || creature.Controller is not { } opponent || opponent != game.ActivePlayer || opponent == game.Self
            || !live.AreOpponents(game.Self.Id, opponent.Id)) return 0;
        var effects = live.Services.Effects;
        var costs = live.Services.AttackRestrictions;
        var eligible = CombatDeclarationRules.EligibleAttackers(opponent, game.AllPlayers, effects);
        if (eligible.Count != 1 || eligible[0] != creature) return 0;
        var offer = new AttackRequest(opponent, eligible, game.AllPlayers, effects, costs);
        if (offer.RequirementsToObey != 0 || !offer.DefendersFor(creature).Contains(game.Self)
            || costs.AsksToPay(creature, game.Self)
            || directed is null && offer.DefendersFor(creature).Count != 1) return 0;
        var blockers = CombatDeclarationRules.EligibleBlockers(game.Self, effects);
        var blocking = new BlockRequest(game.Self, [creature], blockers, effects, costs);
        return blockers.Any(blocker => WinsFight(blocker, creature) && FreeBlock(blocking, blocker, creature))
            ? Math.Max(1, creature.GetEffectivePower()) : 0;
    }

    private static bool FreeBlock(BlockRequest offer, Permanent blocker, Permanent attacker)
    {
        var plan = new BlockPlan([new(blocker, attacker)]);
        return offer.CostOf(plan) is null && offer.Check(plan) is null;
    }

    private static bool WinsFight(Permanent winner, Permanent loser) =>
        !CombatAbilities.HasIndestructible(loser) && !CombatAbilities.HasFirstStrike(loser)
        && !CombatAbilities.HasDoubleStrike(loser) && !CombatAbilities.HasDeathtouch(loser)
        && winner.CombatDamagePower() >= loser.GetEffectiveToughness()
        && loser.CombatDamagePower() < winner.GetEffectiveToughness();
}
