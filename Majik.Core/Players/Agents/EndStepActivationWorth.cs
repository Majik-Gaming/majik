using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Game.Activating;
using Majik.Core.Payments;
using Majik.Core.Simulation;
using Majik.Core.Stack;

namespace Majik.Core.Players.Agents;

/// <summary>Prices the object a temporary combat change or shield gives up at the next end step (CR 603.7, 608.2c).</summary>
internal static class EndStepActivationWorth
{
    internal static bool HasCombatActivation(Player player)
    {
        var board = player.Zones.Battlefield.CardsView;
        for (var i = 0; i < board.Count; i++)
        {
            var abilities = board[i].Abilities;
            for (var j = 0; j < abilities.Count; j++)
                if (abilities[j] is IActivatedAbility ability && IsCombatActivation(ability)) return true;
        }
        return false;
    }

    internal static bool IsCombatActivation(IActivatedAbility ability) => ability is ActivatedAbility
    {
        Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions
        {
            Steps: [var first, EffectDef.DelayedObjectAction { Timing: TokenFateTiming.NextEndStep, Subjects: [var who] }],
        } },
    } && TurnChangeRows.Of(first) is { Amount: null, Quoted: null } change
        && (change.Who is Affected.ThisObject && who is Affected.ThisObject
            || change.Who is Affected.Target { Slot: 0 } && who is Affected.Target { Slot: 0 });

    internal static bool IsDelayedShield(IActivatedAbility ability) => ability is ActivatedAbility
    {
        Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions
        {
            Steps: [EffectDef.PreventDamage { Recipient: Affected.Target { Slot: 0 } }, EffectDef.DelayedObjectAction
                { Timing: TokenFateTiming.NextEndStep, Action: TokenFateAction.ReturnToHand, Subjects: [Affected.ThisObject] }],
        } },
    };

    internal static bool RepeatsShield(IActivatedAbility ability) =>
        ability is ActivatedAbility { OnceEachTurn: false } && IsDelayedShield(ability);

    internal static bool RepeatsCombatBoost(IActivatedAbility ability) => ability is ActivatedAbility
    {
        OnceEachTurn: false,
        Costs: [ManaCostCost { ReadsTargets: false }],
        Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions
        {
            Steps: [var first, EffectDef.DelayedObjectAction
                { Timing: TokenFateTiming.NextEndStep, Action: TokenFateAction.Sacrifice, Subjects: [Affected.ThisObject] }],
        } },
    } && TurnChangeRows.Of(first) is
        { Who: Affected.ThisObject, Amount: null, Quoted: null, Power: > 0, Toughness: >= 0, Keywords.Length: 0 };

    internal static (int Value, object? Aim)? Best(ActivatedAbility ability, GameContext game)
    {
        if (ability is not
            {
                Definition: ActivatedAbilityDef { Effect: EffectDef.Instructions
                {
                    Steps: [var first, EffectDef.DelayedObjectAction
                        { Timing: TokenFateTiming.NextEndStep, Subjects: [var departing] } last],
                } }, Source: Permanent source,
            }) return null;

        if (first is EffectDef.PreventDamage { Recipient: Affected.Target { Slot: 0 } } shield
            && last.Action == TokenFateAction.ReturnToHand && departing is Affected.ThisObject)
            return ShieldValue(ability, game, source, shield);

        if (TurnChangeRows.Of(first) is not { Amount: null, Quoted: null } change) return null;
        if (change.Who is Affected.ThisObject && departing is Affected.ThisObject)
            return (ChangeValue(game, ability, change, source, last.Action), null);
        return change.Who is Affected.Target { Slot: 0 } && departing is Affected.Target { Slot: 0 }
            ? TargetedChangeValue(ability, game, change, last.Action)
            : null;
    }

    private static (int, object?) ShieldValue(ActivatedAbility ability, GameContext game, Permanent source,
        EffectDef.PreventDamage shield)
    {
        if (!DamageShieldWorth.DamageIsComing(game)) return (0, null);
        var price = ability.Costs.OfType<ManaCostCost>().Sum(cost => cost.CostFor(game.Self).CheapestTotal)
            + Loss(game, source, TokenFateAction.ReturnToHand);
        return Aim(ability, game, target => DamageShieldWorth.ForActivation(game, shield, target, ability) - price);
    }

    private static (int, object?) TargetedChangeValue(ActivatedAbility ability, GameContext game, TurnChange change,
        TokenFateAction action) =>
        Aim(ability, game, target => target is Permanent creature ? ChangeValue(game, ability, change, creature, action) : 0);

    private static (int, object?) Aim(ActivatedAbility ability, GameContext game, Func<object, int> worth)
    {
        var best = (Value: 0, Aim: (object?)null);
        if (ActivationTargetPreview.Single(ability, game, game.Self.Game?.Services.Effects) is not { } request) return best;
        foreach (var target in request.LegalCandidates)
        {
            var value = worth(target);
            if (value > best.Value) best = (value, target);
        }
        return best;
    }

    private static int ChangeValue(GameContext game, ActivatedAbility ability, TurnChange change, Permanent creature,
        TokenFateAction action)
    {
        var self = game.Self;
        if (creature.Controller != self || !creature.IsEffectivelyCreature()
            || game.Combat is not { DamageStep: CombatState.DamageProgress.Starting } combat
            || game.Stack.ObjectsTopFirst.Any(item => item is ActivatedAbility { Definition: var definition } waiting
                && definition == ability.Definition && waiting.Source == ability.Source
                && (change.Who is Affected.ThisObject || OntoTheStack.TargetsOf(waiting).Contains(creature)))) return 0;

        var bonus = new AttackChange(change.Power, change.Toughness, Trample: change.Keywords.Contains("Trample"));
        if (!combat.BlockersDeclared)
        {
            if (combat.DefenderOf(creature) is not Player opponent) return 0;
            var gainsFlying = change.Keywords.Contains("Flying") && !CombatAbilities.HasFlying(creature);
            var layers = game.Self.Game?.Services.Effects;
            var blockers = BattlefieldGroupGatherer.ControlledBy(opponent).OfType<Permanent>();
            var couldBlock = false;
            foreach (var blocker in blockers)
            {
                if (!BlockLegality.CanBlock(blocker, creature, layers)) continue;
                couldBlock = true;
                if (!gainsFlying || BlockLegality.CanBlock(blocker, creature, layers,
                    attackerFlying: true, blockerCanBlockFlying: CombatAbilities.CanBlockFlying(blocker))) return 0;
            }
            var after = CombatExchangeForecast.Play(opponent, [creature], BlockPlan.None, attackChange: bonus);
            return Ends(after, opponent)
                && (couldBlock || !Ends(CombatExchangeForecast.Play(opponent, [creature], BlockPlan.None), opponent))
                ? SacrificeGain.Win : 0;
        }

        var defender = combat.DefendingPlayerOf(creature);
        if (defender is null && combat.AttackersBlockedBy(creature).Count > 0) defender = self;
        if (defender is null) return 0;
        var fighters = combat.AttackingCreatures().Where(attacker => combat.DefendingPlayerOf(attacker) == defender).ToArray();
        var blocks = new BlockPlan([.. fighters.SelectMany(attacker =>
            combat.BlockersOf(attacker).Select(blocker => new BlockerDeclaration(blocker, attacker)))]);
        var before = CombatExchangeForecast.Play(defender, fighters, blocks);
        if (defender != self && Ends(before, defender)) return 0;
        var afterChange = CombatExchangeForecast.Play(defender, fighters, blocks, attackChange: bonus, changedCreature: creature);
        if (defender == self ? Ends(before, self) && !Ends(afterChange, self) : Ends(afterChange, defender)
            || combat.DefenderOf(creature) == defender && !combat.IsBlocked(creature)
                && RepeatedBoostWins(game, ability, defender, fighters, blocks, creature, bonus))
            return SacrificeGain.Win;

        var loss = afterChange.Departures.Contains(creature) ? 0 : Loss(game, creature, action);
        var improvement = Exchange(afterChange, self) - Exchange(before, self);
        if (loss > 0) return improvement - loss;
        return improvement + (defender == self ? Damage(before, self) - Damage(afterChange, self)
            : Damage(afterChange, defender) - Damage(before, defender));
    }

    // CR 602.2b, 603.7: each activation pays again, while all of the delayed sacrifices name the same object.
    private static bool RepeatedBoostWins(GameContext game, ActivatedAbility ability, Player defender,
        IReadOnlyList<Permanent> attackers, BlockPlan blocks, Permanent creature, AttackChange bonus)
    {
        if (!RepeatsCombatBoost(ability)) return false;
        var total = ActivationTotal.Of(Activatable.Of(ability), ability.Costs, game.Self, []);
        if (total.Match.HasX || total.Match.PhyrexianPips.Count != 0) return false;
        var mana = new ManaAvailability(PaymentContext.For(game.Self));
        var most = total.Match.IsZero
            ? (int)Math.Min(int.MaxValue, Math.Max(defender.LifeTotal, 10L) - Math.Min(0, creature.CombatDamagePower()))
            : mana.Potential / total.Match.CheapestTotal;
        most = Math.Min(most, int.MaxValue / Math.Max(bonus.Power, bonus.Toughness));
        var least = 1;
        while (least < most)
        {
            var probe = least + (int)(((long)most - least + 1) / 2);
            if (CanPayRepeatedMana(total, mana, ability, probe)) least = probe;
            else most = probe - 1;
        }
        return least > 1 && Ends(CombatExchangeForecast.Play(defender, attackers, blocks,
            attackChange: bonus with { Power = bonus.Power * least, Toughness = bonus.Toughness * least },
            changedCreature: creature), defender);
    }

    internal static bool CanPayRepeatedMana(GameContext game, ActivatedAbility ability, int uses)
    {
        if (ability.Costs is not [ManaCostCost { ReadsTargets: false }]) return false;
        var total = ActivationTotal.Of(Activatable.Of(ability), ability.Costs, game.Self, []);
        return !total.Match.HasX && total.Match.PhyrexianPips.Count == 0
            && CanPayRepeatedMana(total, new ManaAvailability(PaymentContext.For(game.Self)), ability, uses);
    }

    private static bool CanPayRepeatedMana(TotalCost total, ManaAvailability mana, ActivatedAbility ability, int uses) =>
        total.Match.IsZero || mana.CanPayWithAnySource(total.Match.RepeatSymbols(uses), total.Spend, ability.Source)
            == ManaAffordability.Payable;

    private static int Exchange(CombatExchangeForecast.Outcome exchange, Player self) =>
        exchange.Departures.Sum(creature => (creature.Controller == self ? -1 : 1) * SacrificeTradePolicy.GiveUpValue(creature));

    private static int Damage(CombatExchangeForecast.Outcome exchange, Player player) =>
        exchange.Hits.Where(hit => hit.Recipient == player).Sum(hit => hit.Amount);

    private static bool Ends(CombatExchangeForecast.Outcome exchange, Player player)
    {
        var harm = default(OpponentThreat.Harm);
        foreach (var hit in exchange.Hits)
            if (hit.Recipient == player) harm += OpponentThreat.HarmOf(hit.Source, hit.Amount);
        return harm.Kills(player);
    }

    private static int Loss(GameContext game, Permanent objectLeaving, TokenFateAction action) =>
        DelayedCombatValue.WillLeave(objectLeaving, action, game.Self) && !SacrificeSituation.IsDoomed(objectLeaving)
            && game.Self.Game?.Services.Triggers.AnyDelayed((objectLeaving, action), static (waiting, at, _) =>
                waiting.Program is TriggerProgram.DelayedActionProgram { Timing: TokenFateTiming.NextEndStep } departure
                && departure.Action == at.action && waiting.About.Names(at.objectLeaving)
                && (at.action != TokenFateAction.Sacrifice || waiting.Controller == at.objectLeaving.Controller)) != true
            ? SacrificeTradePolicy.GiveUpValue(objectLeaving) : 0;
}
