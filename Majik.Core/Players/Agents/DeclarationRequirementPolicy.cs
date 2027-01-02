using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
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
        if (rule.Action != DeclarationAction.Attack) return FightOf(game, source, effect, requests, spell).Worth > 0;
        return LoneAttacker(game) is { } lone && AttackWorth(game, lone, rule.Player) > 0 && Names(lone);

        bool Names(Permanent creature)
        {
            if (effect.Who is Affected.Target target && target.Slot < requests.Count)
                return Candidates(game, source, requests[target.Slot], spell).Contains(creature);
            if (effect.Who is not Affected.Each group) return effect.Who.FromSource(source) == creature;
            return rule.GroupController is { } controller && controller.Slot < requests.Count
                ? creature.Controller is { } seat && group.Includes(creature, seat)
                    && Candidates(game, source, requests[controller.Slot], spell).Contains(seat)
                : group.Includes(creature, game.Self);
        }
    }

    private static IReadOnlyList<object> Candidates(GameContext game, ICard source, TargetRequest request, bool spell) =>
        TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(game.Self, source, SourceIsSpell: spell));

    /// <summary>An instruction that makes creatures block: who attacks, who blocks, and what the same instructions do to
    /// the attacker first. A null slot is the source or what it is attached to.</summary>
    internal readonly record struct ForcedBlock(DeclarationRequirement Duty, Affected Attacker, int? AttackerSlot,
        int? BlockerSlot, AttackChange Change);

    internal static ForcedBlock? Read(EffectDef? effect)
    {
        var joined = effect as EffectDef.Instructions;
        var rule = (joined?.Steps.FirstOrDefault(IsForcedBlock) ?? effect) as EffectDef.RestrictCombat;
        if (rule is null || !IsForcedBlock(rule)) return null;
        var duty = rule.Requirement!;
        var attacker = duty.Action == DeclarationAction.Block ? duty.Opposite! : rule.Who;
        var slot = (attacker as Affected.Target)?.Slot;
        var change = default(AttackChange);
        if (joined is not null && slot is not null)
            foreach (var step in joined.Steps)
                change += step.SizeChangeAt(slot.Value);
        return new(duty, attacker, slot, duty.Action == DeclarationAction.Block ? (rule.Who as Affected.Target)?.Slot : null, change);

        static bool IsForcedBlock(EffectDef step) =>
            step is EffectDef.RestrictCombat { Requirement.Action: DeclarationAction.Block or DeclarationAction.BeBlocked };
    }

    /// <summary>The best fight the whole instruction can force now, from what its targets may be.</summary>
    internal static ForcedBlockForecast.Fight FightOf(GameContext game, ICard source, EffectDef effect,
        IReadOnlyList<TargetRequest> requests, bool spell)
    {
        if (Read(effect) is not { } forced || ForcedBlockForecast.For(game) is not { } fights) return default;
        var attackers = forced.AttackerSlot is { } first ? Pool(first) : OfSource(forced.Attacker, source);
        return forced.Duty.Action == DeclarationAction.BeBlocked
            ? fights.BestLure(attackers, forced.Duty.Eligible, source as Permanent, forced.Change)
            : forced.BlockerSlot is { } second ? fights.BestBlock(attackers, Pool(second), forced.Change) : default;

        IEnumerable<Permanent> Pool(int slot) => slot < requests.Count
            ? Candidates(game, source, requests[slot], spell).OfType<Permanent>() : [];
    }

    // CR 508.3a: an attachment's "whenever equipped creature attacks, ... block it" names what it is attached to.
    internal static IReadOnlyList<Permanent> OfSource(Affected attacker, ICard source) =>
        (attacker is Affected.TriggeringPermanent ? (source as Permanent)?.AttachedTo : attacker.FromSource(source))
            is { } permanent ? [permanent] : [];

    internal static int AttackWorth(GameContext game, Permanent creature, AttackPlayer? directed)
    {
        if (creature.Controller != game.ActivePlayer || LoneAttacker(game) != creature) return 0;
        var live = game.Self.Game!;
        var effects = live.Services.Effects;
        var costs = live.Services.AttackRestrictions;
        var offer = new AttackRequest(game.ActivePlayer!, [creature], game.AllPlayers, effects, costs);
        if (offer.RequirementsToObey != 0 || !offer.DefendersFor(creature).Contains(game.Self)
            || costs.AsksToPay(creature, game.Self)
            || directed is null && offer.DefendersFor(creature).Count != 1) return 0;
        var blockers = CombatDeclarationRules.EligibleBlockers(game.Self, effects);
        var blocking = new BlockRequest(game.Self, [creature], blockers, effects, costs);
        return blockers.Any(Wins) ? Math.Max(1, creature.GetEffectivePower()) : 0;

        bool Wins(Permanent blocker)
        {
            var plan = new BlockPlan([new(blocker, creature)]);
            if (blocking.CostOf(plan) is not null || blocking.Check(plan) is not null) return false;
            var lost = CombatExchangeForecast.Play(game.Self, [creature], plan).Departures;
            return lost.Contains(creature) && !lost.Contains(blocker);
        }
    }

    // Forcing one of several attackers would send the others along against the same blockers, which no rule here weighs.
    private static Permanent? LoneAttacker(GameContext game) =>
        game.CurrentPhase == StepStateType.BeginningOfCombat && game.Self.Game is { } live
            && game.ActivePlayer is { } active && active != game.Self && live.AreOpponents(game.Self.Id, active.Id)
            && CombatDeclarationRules.EligibleAttackers(active, game.AllPlayers, live.Services.Effects) is [var only] ? only : null;
}
