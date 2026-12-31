using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Rules;
using Majik.Core.Stack;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Players.Agents;

/// <summary>Values finite shields from public damage on the stack or combat after blockers, and scores the
/// public consequences of simultaneous sources (CR 120.3, 615.7).</summary>
internal static class DamageShieldWorth
{
    internal static int Share(DamageIntent first, DamageIntent later, int minimum, int maximum) =>
        Loss(first) >= Loss(later) ? maximum : minimum;

    internal static int For(GameContext game, EffectDef.PreventDamage shield, object recipient) =>
        For(game, shield, recipient, 1);

    internal static int ForActivation(GameContext game, EffectDef.PreventDamage shield, object recipient,
        ActivatedAbility activation) => For(game, shield, recipient, AffordableUses(game, activation));

    // Each resolution adds another pool (CR 615.7). For a repeatable mana-only ability, look at
    // the pools already payable with floating mana before ruling out saving the recipient.
    private static int AffordableUses(GameContext game, ActivatedAbility activation)
    {
        if (activation.OnceEachTurn || activation.Costs is not [ManaCostCost mana] || mana.ReadsTargets)
            return 1;
        var spend = ManaSpendContext.ForAbilityCost(activation.Source as ICard);
        var cost = mana.CostFor(game.Self, spend);
        if (cost.HasX || cost.HybridPips.Count > 0 || cost.PhyrexianPips.Count > 0 || cost.Snow > 0
            || cost.HasSpendColors || cost.TotalValue == 0)
            return 1;
        var available = game.Self.ManaPool.CountsFor(spend);
        var uses = available.Total / cost.TotalValue;
        Limit(available.White, cost.White);
        Limit(available.Blue, cost.Blue);
        Limit(available.Black, cost.Black);
        Limit(available.Red, cost.Red);
        Limit(available.Green, cost.Green);
        Limit(available.Colorless, cost.Colorless);
        return Math.Max(1, uses);

        void Limit(int have, int need)
        {
            if (need > 0) uses = Math.Min(uses, have / need);
        }
    }

    private static int For(GameContext game, EffectDef.PreventDamage shield, object recipient, int uses)
    {
        if (recipient is Player player && player != game.Self
            || recipient is Permanent permanent && permanent.Controller != game.Self) return 0;
        var pool = AmountForecast.For(shield.Amount, game.Self, null, null) ?? 0;
        if (pool <= 0) return 0;
        var affordablePool = (long)pool * uses;

        var preview = game.Self.Replacements?.PreviewDamageSequence(greatest: false);
        var life = 0;
        var poison = 0;
        var deathtouchDamage = 0;
        if (!shield.CombatOnly)
            foreach (var entry in game.Stack.TargetableOnStack())
            {
                if (DamageSourceScope.SourceOf(StackEntry.Unwrap(entry)) is not Card source
                    || ChosenSourceShieldWorth.EffectOf(StackEntry.Unwrap(entry), game) is not { } effect) continue;
                if (effect == shield && WaitsForRecipient(entry, recipient, shield)) return 0;
                var value = ComingFrom(effect, StackEntry.Unwrap(entry), source, recipient);
                Add(source, value, combat: false);
            }

        if (game.Combat is { BlockersDeclared: true, CombatDamageDealt: false } combat)
        {
            if (recipient is Permanent creature && creature.IsEffectivelyCreature())
                foreach (var fighter in SacrificeSituation.Fighting(combat, creature))
                    Add(fighter, fighter.CombatDamagePower(), combat: true);

            foreach (var attacker in combat.AttackingCreatures())
                if (combat.IsUnblocked(attacker) && ReferenceEquals(combat.DefenderOf(attacker), recipient))
                    Add(attacker, attacker.CombatDamagePower(), combat: true);
        }

        if (recipient is Player you)
        {
            var poisonNeeded = poison > 0 ? poison + you.PoisonCounters - Player.LethalPoisonCounters + 1 : 0;
            var lifeNeeded = life > 0 ? life - you.LifeTotal + 1 : 0;
            var needed = Math.Max(0, poisonNeeded) + Math.Max(0, lifeNeeded);
            return needed > affordablePool ? 0 : needed > 0 ? SacrificeGain.Win : Math.Min(pool, life + poison);
        }
        if (recipient is not Permanent target) return 0;

        // For a creature, value the shield when it changes survival. If one point of a deathtouch hit gets
        // through, there is still lethal damage. Other permanents lose loyalty or defense for every point.
        if (!target.IsEffectivelyCreature()) return Math.Min(pool, life + poison);
        var damage = life + poison;
        var remaining = target.GetEffectiveToughness() - target.MarkedDamage;
        if (deathtouchDamage == 0 && damage < remaining) return 0;
        return deathtouchDamage <= affordablePool && damage - affordablePool < remaining ? SacrificeTradePolicy.Value(target) + 1 : 0;

        void Add(Card source, int amount, bool combat)
        {
            if (amount <= 0 || DamageFunnel.IntentFor(recipient, amount, source, combat) is not { } hit) return;
            if (game.Self.Replacements?.CantBePrevented(hit) == true) return;
            var judged = preview is null ? hit : preview(hit);
            if (judged is null || !ReferenceEquals(judged.Target, recipient)) return;
            if (recipient is Player && judged.SourceInfo?.PoisonToPlayers == true) poison += judged.Amount;
            else life += judged.Amount;
            if (judged.SourceInfo?.Deathtouch == true) deathtouchDamage += judged.Amount;
        }
    }

    private static bool WaitsForRecipient(IStackObject entry, object recipient, EffectDef.PreventDamage shield) =>
        shield.Recipient is Affected.Target && OntoTheStack.TargetsOf(entry).Contains(recipient)
        || shield.Players == DamagedPlayers.You && entry.Controller == recipient
        || shield.Recipient is Affected.ThisObject && DamageSourceScope.SourceOf(StackEntry.Unwrap(entry)) == recipient;

    private static int ComingFrom(EffectDef effect, object? item, Card source, object recipient)
    {
        if (effect is EffectDef.Sequence sequence) return sequence.Steps.Sum(step => ComingFrom(step, item, source, recipient));
        if (item is not IStackObject entry || effect is not EffectDef.DealDamage { Dealer: null } damage) return 0;
        var names = damage.Recipient is Affected.Target && OntoTheStack.TargetsOf(entry).Contains(recipient)
            || damage.Recipient is Affected.Each each && recipient is Permanent permanent && each.IncludesFor(entry, permanent);
        if (!names && recipient is Player player)
            names = damage.Players == DamagedPlayers.Each
                || damage.Players == DamagedPlayers.You && entry.Controller == player
                || damage.Players == DamagedPlayers.Opponents && ContextOpponents.AreOpposed(entry.Controller, player);
        if (!names) return 0;
        return damage.Amount is QuantityDef.X && item is Spell spell ? spell.ChosenX ?? 0
            : AmountForecast.For(damage.Amount, entry.Controller, item is Spell ? source : null, source as Permanent) ?? 0;
    }

    private static int Loss(DamageIntent hit) => hit.Target switch
    {
        Player p when hit.SourceInfo?.PoisonToPlayers == true =>
            hit.Amount + p.PoisonCounters >= Player.LethalPoisonCounters ? 4 : 2,
        Player p => LifePayment.IsLethal(p, hit.Amount) ? 4 : 1,
        Permanent p when p.IsEffectivelyCreature() => hit.SourceInfo?.Deathtouch == true
            || hit.Amount + p.MarkedDamage >= p.GetEffectiveToughness() ? 4 : 1,
        _ => 1,
    };
}
