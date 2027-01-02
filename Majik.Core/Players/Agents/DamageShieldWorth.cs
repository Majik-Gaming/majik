using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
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
        For(game, shield, recipient, activation: null);

    internal static int ForActivation(GameContext game, EffectDef.PreventDamage shield, object recipient,
        ActivatedAbility activation) => For(game, shield, recipient, activation);

    /// <summary>What a chosen target is worth: with radiance, every creature the shield spreads to.</summary>
    internal static int ForTarget(GameContext game, EffectDef.PreventDamage shield, object candidate,
        int? announcedX = null, ActivatedAbility? activation = null, Func<Permanent, bool>? givesUp = null)
    {
        if (shield.Recipient is not Affected.SharingAColor || candidate is not Permanent target)
            return For(game, shield, candidate, activation, announcedX);
        var pool = PointsFor(shield, game, announcedX);
        return pool <= 0 ? 0 : Total(Affected.SharingAColor.Group(target, game.AllPlayers)
            .Where(each => givesUp?.Invoke(each) != true)
            .Select(each =>
            {
                var value = Worth(game, On(game, shield, each), each, pool, activation);
                return ContextOpponents.AreOpposed(game.Self, each.Controller) ? -value : value;
            }));
    }

    // Keep the legal-target search off idle priority windows. Use the same stack damage shapes as ComingFrom.
    internal static bool DamageIsComing(GameContext game)
    {
        if (game.Combat is { BlockersDeclared: true, CombatDamageDealt: false } combat && combat.AttackRecords.Count > 0)
            return true;
        if (game.Stack.IsEmpty) return false;
        foreach (var stacked in game.Stack.TargetableOnStack())
            if (CanDealDamage(ChosenSourceShieldWorth.EffectOf(StackEntry.Unwrap(stacked), game))) return true;
        return false;
    }

    private static bool CanDealDamage(EffectDef? effect) =>
        effect is EffectDef.DealDamage { Dealer: null }
        || effect is EffectDef.Sequence sequence && sequence.Steps.Any(CanDealDamage);

    /// <summary>What a shield for each permanent of a group is worth (CR 615.11), without those the price gives up.</summary>
    internal static int ForGroup(GameContext game, EffectDef.PreventDamage shield, Affected.Each group,
        Permanent? source, Func<Permanent, bool>? givesUp, ActivatedAbility? activation) =>
        Total(game.AllPlayers.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>())
            .Where(permanent => group.Includes(permanent, game.Self, source) && givesUp?.Invoke(permanent) != true)
            .Select(permanent => For(game, shield, permanent, activation)));

    // A lethal hit to the bot is worth a win, which does not add up.
    private static int Total(IEnumerable<int> values) =>
        (int)Math.Min(SacrificeGain.Win, values.Sum(value => (long)value));

    // Each resolution adds another pool (CR 615.7). Count the whole cost of enough activations to save the creature.
    private static bool CanAffordRepeats(GameContext game, ActivatedAbility activation, int uses, Permanent? saving)
    {
        const int mostForecastUses = 8;
        if (uses > mostForecastUses || activation.OnceEachTurn) return false;
        if (EndStepActivationWorth.IsDelayedShield(activation))
            return EndStepActivationWorth.CanPayRepeatedMana(game, activation, uses);
        if (activation.Costs is [PayLifeCost life])
        {
            if (saving is null) return false;
            var price = (long)uses * life.Amount;
            return price <= SacrificeTradePolicy.Value(saving) && LifePayment.CanPay(game.Self, (int)price)
                && !LifePayment.IsLethal(game.Self, (int)price);
        }
        if (activation.Costs is not [ManaCostCost mana] || mana.ReadsTargets) return false;

        // Use the default payment from floating mana for each activation.
        var spend = ManaSpendContext.ForAbilityCost(activation.Source as ICard);
        var cost = mana.CostFor(game.Self, spend);
        if (cost.HasX || cost.IsZero) return false;

        var payment = TotalCost.OfMana(cost.PayPhyrexian([]).ForPaymentBy(game.Self), spend);
        var pool = game.Self.ManaPool;
        for (var use = 0; use < uses; use++)
        {
            if (Payment.PoolAfterPayment(pool, payment) is not { } after) return false;
            pool = after;
        }
        return true;
    }

    private static int PointsFor(EffectDef.PreventDamage shield, GameContext game, int? announcedX) =>
        shield.Amount is QuantityDef.X ? announcedX ?? 0
            : AmountForecast.For(shield.Amount, game.Self, null, null) ?? 0;

    private static int For(GameContext game, EffectDef.PreventDamage shield, object recipient,
        ActivatedAbility? activation, int? announcedX = null)
    {
        if (!IsOwn(game, recipient)) return 0;
        var pool = PointsFor(shield, game, announcedX);
        return pool <= 0 ? 0 : Worth(game, On(game, shield, recipient), recipient, pool, activation);
    }

    internal static (int Value, object? Aim, int X) BestX(GameContext game, EffectDef.PreventDamage shield,
        IReadOnlyList<object> candidates, int largest)
    {
        var best = (Value: 0, Aim: (object?)null, X: 0);
        if (largest <= 0) return best;
        foreach (var candidate in candidates)
        {
            if (!IsOwn(game, candidate)) continue;
            var coming = On(game, shield, candidate);
            var value = Worth(game, coming, candidate, largest, activation: null);
            if (value <= best.Value) continue;
            var x = coming.Needed > 0 ? coming.Needed : Math.Min(largest, coming.Uncovered);
            best = (value, candidate, x);
        }
        return best;
    }

    /// <summary>CR 615.7: for a spell's shields of up to <paramref name="total"/> points on the recipient, the fewest worth
    /// anything now and what the whole total is worth; none when even that is worth nothing. The damage is read once.</summary>
    internal static (int Least, int Whole) OfUpTo(GameContext game, object recipient, int total)
    {
        if (!IsOwn(game, recipient) || total <= 0) return default;
        var coming = On(game, new EffectDef.PreventDamage(new Affected.Target(0), new QuantityDef.Fixed(total)), recipient);
        var whole = Worth(game, coming, recipient, total, activation: null);
        // A hit that kills takes what saves from it; any other damage is worth a single point.
        return whole <= 0 ? default : (Math.Max(1, coming.Needed), whole);
    }

    private static bool IsOwn(GameContext game, object recipient) =>
        !(recipient is Player player && player != game.Self
            || recipient is Permanent permanent && permanent.Controller != game.Self);

    // What would reach the recipient: how much no waiting shield covers, and how many points keep it alive.
    private readonly record struct Coming(int Uncovered, int Needed);

    private static Coming On(GameContext game, EffectDef.PreventDamage shield, object recipient)
    {
        var preview = game.Self.Replacements?.PreviewProposedDamageSequence(greatest: false);
        var life = 0;
        var poison = 0;
        var deathtouchDamage = 0;
        var covered = 0;
        var spare = 0;
        var spareCombat = 0;
        // Bottom to top. A waiting shield resolves before the damage below it and before combat damage,
        // and after the damage above it.
        var stack = game.Stack.TargetableOnStack();
        var start = stack.Count;
        while (start > 0 && !TurnDamageWorth.OwnPrevention(stack[start - 1], game.Self)) start--;
        // We can decide about combat and everything below our own prevention after it resolves (CR 117.3b).
        for (var index = start; index < stack.Count; index++)
        {
            if (StackEntry.Unwrap(stack[index]) is not IStackObject entry) continue;
            if (DamageSourceScope.SourceOf(entry) is not Card source
                || ChosenSourceShieldWorth.EffectOf(entry, game) is not { } effect) continue;
            if (!shield.CombatOnly)
                Add(source, ComingFrom(effect, entry, source, recipient), combat: false);
            // No pool from this entry can cover a hit above it. Only combat could use a surplus (CR 117.3b).
            if (life + poison == covered && (start != 0 || game.Combat is not { BlockersDeclared: true, CombatDamageDealt: false }))
                continue;
            var (points, combatPoints) = WaitingShields(game, entry, source, effect, recipient);
            var used = Math.Min(points, life + poison - covered);
            covered += used;
            spare += points - used;
            spareCombat += combatPoints;
        }
        var beforeCombat = life + poison;

        if (start == 0 && game.Combat is { BlockersDeclared: true, CombatDamageDealt: false } combat)
        {
            if (recipient is Permanent creature && creature.IsEffectivelyCreature())
                foreach (var fighter in SacrificeSituation.Fighting(combat, creature))
                    Add(fighter, fighter.CombatDamagePower(), combat: true);

            foreach (var attacker in combat.AttackingCreatures())
                if (combat.IsUnblocked(attacker) && ReferenceEquals(combat.DefenderOf(attacker), recipient))
                    Add(attacker, attacker.CombatDamagePower(), combat: true);
        }
        covered += Math.Min(spare + spareCombat, life + poison - beforeCombat);

        if (recipient is Player you)
        {
            var poisonNeeded = poison > 0 ? poison + you.PoisonCounters - Player.LethalPoisonCounters + 1 : 0;
            var lifeNeeded = life > 0 ? life - you.LifeTotal + 1 : 0;
            var lethal = Math.Max(0, poisonNeeded) + Math.Max(0, lifeNeeded);
            return new(life + poison - covered, Math.Max(0, lethal - covered));
        }
        if (recipient is not Permanent target) return default;

        // For a creature, value the shield when it changes survival. If one point of a deathtouch hit gets
        // through, there is still lethal damage. Other permanents lose loyalty or defense for every point.
        if (!target.IsEffectivelyCreature()) return new(life + poison - covered, 0);
        var damage = life + poison;
        var remaining = target.GetEffectiveToughness() - target.MarkedDamage;
        return new(damage - covered, Math.Max(deathtouchDamage, damage - remaining + 1) - covered);

        void Add(Card source, int amount, bool combat)
        {
            if (amount <= 0 || DamageFunnel.IntentFor(recipient, amount, source, combat) is not { } hit) return;
            if (game.Self.Replacements?.CantBePrevented(hit) == true) return;
            var judged = preview is null ? hit : preview(hit, null, combat ? 1 : 0);
            if (judged is null || !ReferenceEquals(judged.Target, recipient)) return;
            if (recipient is Player && judged.SourceInfo?.PoisonToPlayers == true) poison += judged.Amount;
            else life += judged.Amount;
            if (judged.SourceInfo?.Deathtouch == true) deathtouchDamage += judged.Amount;
        }
    }

    private static int Worth(GameContext game, Coming coming, object recipient, int pool, ActivatedAbility? activation)
    {
        if (recipient is Player)
            return !CanPrevent(coming.Needed) ? 0
                : coming.Needed > 0 ? SacrificeGain.Win : Math.Min(pool, coming.Uncovered);
        if (recipient is not Permanent target) return 0;
        if (!target.IsEffectivelyCreature()) return Math.Min(pool, coming.Uncovered);
        return coming.Needed > 0 && CanPrevent(coming.Needed, target) ? SacrificeTradePolicy.Value(target) + 1 : 0;

        bool CanPrevent(int needed, Permanent? saving = null)
        {
            var uses = 1 + Math.Max(0, needed - 1) / pool;
            if (uses > 1 && (activation is null || !CanAffordRepeats(game, activation, uses, saving))) return false;
            var price = activation is null ? 0L : (long)uses * BotLifePolicy.ActivationLifePaidBy(activation, game.Self);
            return price == 0 || !LifePayment.IsLethal(game.Self,
                (int)Math.Clamp(LifeComingAt(game) - (saving is null ? (long)uses * pool : 0) + price, 0, int.MaxValue));
        }
    }

    // CR 119.4, 704.5a: life paid for a shield is gone when the damage already on its way to the bot arrives.
    private static long LifeComingAt(GameContext game)
    {
        var you = game.Self;
        var preview = you.Replacements?.PreviewDamageSequence(greatest: false);
        var life = 0L;
        foreach (var entry in game.Stack.TargetableOnStack().Select(StackEntry.Unwrap).OfType<IStackObject>())
            if (DamageSourceScope.SourceOf(entry) is Card source && ChosenSourceShieldWorth.EffectOf(entry, game) is { } effect)
                Add(source, ComingFrom(effect, entry, source, you), combat: false);

        if (game.Combat is not { CombatDamageDealt: false } combat) return life;
        foreach (var attacker in combat.AttackingCreatures())
        {
            if (!ReferenceEquals(combat.DefenderOf(attacker), you)) continue;
            var through = attacker.CombatDamagePower();
            if (combat.BlockersDeclared && !combat.IsUnblocked(attacker))
                through = CombatAbilities.HasTrample(attacker)
                    ? through - combat.BlockersOf(attacker).Sum(blocker => CombatDamageAssignment.Lethal(attacker, blocker)) : 0;
            for (var strikes = CombatAbilities.HasDoubleStrike(attacker) ? 2 : 1; strikes > 0; strikes--)
                Add(attacker, through, combat: true);
        }
        return life;

        void Add(Card source, int amount, bool combat)
        {
            if (amount <= 0 || DamageFunnel.IntentFor(you, amount, source, combat) is not { } hit) return;
            var judged = preview is null || you.Replacements?.CantBePrevented(hit) == true ? hit : preview(hit);
            if (judged is not null && ReferenceEquals(judged.Target, you) && judged.SourceInfo?.PoisonToPlayers != true)
                life += judged.Amount;
        }
    }

    // CR 608.2b, 615.7: the division follows the announced positions through changes of targets; illegal
    // targets keep their positions but lose their shares. A group is read from its still-legal anchor.
    private static (int Any, int Combat) WaitingShields(GameContext game, IStackObject entry, Card source,
        EffectDef effect, object recipient, int offset = 0)
    {
        if (effect is EffectDef.Sequence sequence)
        {
            var (any, combat) = (0, 0);
            foreach (var step in sequence.Steps)
            {
                var (points, combatPoints) = WaitingShields(game, entry, source, step, recipient, offset);
                any += points;
                combat += combatPoints;
            }
            return (any, combat);
        }
        if (effect is EffectDef.Modal modal && entry is Spell { Program.Modes: [var chosen], ChosenX: not null }
            && modal.Modes[chosen] is { Effect: EffectDef.PreventDamage { Amount: QuantityDef.X } } mode)
        {
            var firstSlot = 0;
            for (var index = 0; index < chosen; index++) firstSlot += Math.Max(1, modal.Modes[index].Targets.Count);
            return WaitingShields(game, entry, source, mode.Effect, recipient, firstSlot);
        }
        if (effect is EffectDef.PreventDividedDamage divided)
        {
            var (slot, shares) = entry switch
            {
                Spell spell => (spell.DamageDivisionSlot, spell.ChosenDamageDivision),
                ActivatedAbility ability => (ability.DamageDivision?.TargetSlotIndex, ability.ChosenDamageDivision),
                TriggeredAbility trigger => (trigger.DamageDivision?.TargetSlotIndex, trigger.ChosenDamageDivision),
                _ => default,
            };
            if (shares is not { Count: > 0 }) return default;
            var targets = LegalTargets(game, entry, slot ?? divided.TargetSlot + offset, recipient);
            foreach (var share in shares)
                if ((uint)share.TargetSlotPosition < (uint)targets.Count
                    && ReferenceEquals(targets[share.TargetSlotPosition], recipient))
                    return (share.Amount, 0);
            return default;
        }
        if (effect is not EffectDef.PreventDamage shield || !WaitsForRecipient(game, entry, recipient, shield, offset))
            return default;
        var amount = shield.Amount is QuantityDef.X && entry is ActivatedAbility abilityWithX
            ? abilityWithX.AnnouncedX ?? 0 : Points(shield.Amount, entry, source);
        return shield.CombatOnly ? (0, amount) : (amount, 0);
    }

    private static IReadOnlyList<object?> LegalTargets(GameContext game, IStackObject entry, int slot, object? recipient = null)
    {
        // Direct and divided shields can only help a named object. Radiance must still recheck its anchor
        // even when the recipient is not a target (CR 608.2b, 615.11).
        if (entry is Spell spell) return spell.LegalTargetsInSlot(slot, game, recipient);
        if (recipient is not null)
        {
            var held = entry switch
            {
                ActivatedAbility ability => ability.HeldTargetsForChange,
                TriggeredAbility trigger => trigger.HeldTargetsForChange,
                _ => null,
            };
            if (held is null || (uint)slot >= (uint)held.Slots.Count || !held.Slots[slot].Any(target => target.Names(recipient)))
                return [];
        }
        var targets = entry switch
        {
            ActivatedAbility ability => ability.RecheckTargets(game).Legal,
            TriggeredAbility trigger => trigger.RecheckTargets(game).Legal,
            _ => [],
        };
        return (uint)slot < (uint)targets.Count ? targets[slot] : [];
    }

    private static bool WaitsForRecipient(GameContext game, IStackObject entry, object recipient,
        EffectDef.PreventDamage shield, int offset) =>
        shield.Recipient is Affected.Target target && LegalTargets(game, entry, target.Slot + offset, recipient).Contains(recipient)
        || shield.Recipient is Affected.SharingAColor radiance && LegalTargets(game, entry, radiance.Slot + offset)
            .OfType<Permanent>().Any(anchor => Affected.SharingAColor.Group(anchor, game.AllPlayers).Contains(recipient))
        || shield.Recipient is Affected.Each each && recipient is Permanent permanent && each.IncludesFor(entry, permanent)
        || shield.Players == DamagedPlayers.You && entry.Controller == recipient
        || shield.Players == DamagedPlayers.Each && recipient is Player
        || shield.Recipient is Affected.ThisObject && DamageSourceScope.SourceOf(entry) == recipient;

    private static int Points(QuantityDef amount, IStackObject entry, Card source) =>
        amount is QuantityDef.X && entry is Spell spell ? spell.ChosenX ?? 0
            : AmountForecast.For(amount, entry.Controller, entry is Spell ? source : null, source as Permanent) ?? 0;

    internal static int ComingFrom(EffectDef effect, object? item, Card source, object recipient)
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
        return Points(damage.Amount, entry, source);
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
