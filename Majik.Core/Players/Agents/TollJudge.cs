using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' one judge of what a declaration costs (CR 508.1g-j, 509.1d-f). The bot agrees to the cost
/// of the declaration it returns. No requirement forces payment (CR 508.1d, 509.1c). After a reversal
/// for nonpayment (CR 734.1) it chooses only free attacks and blocks. It reads public information and
/// the bot's own hand.
/// </summary>
public static class TollJudge
{
    public static CombatPlan Attacks(GameContext ctx, CombatPlan plan)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(plan);
        if (ctx.AttackDeclaration is not { } request) return plan;
        plan = DamageEventCombatRisk.WithRequired(request, plan);
        // CR 508.1b-d. Repair can change the defender, so judge costs only after settling the board.
        if (request.CheckBoard(plan) is not null) plan = request.Settle(plan);
        return request.CostOf(plan) is null ? plan : TaxedAttacks(ctx, request, plan);
    }

    // Keep the captured request and the lists off the ordinary, untaxed path.
    private static CombatPlan TaxedAttacks(GameContext ctx, AttackRequest request, CombatPlan plan)
    {
        var refused = request.Unpaid;
        var chosen = new List<AttackerDeclaration>();
        var taxed = new List<AttackerDeclaration>();
        foreach (var attack in plan.Attackers)
            (Toll(request, attack) == 0 ? chosen : taxed).Add(attack);
        var kills = refused ? [] : Kills(request, plan, chosen, taxed);
        chosen.AddRange(kills);
        taxed.RemoveAll(kills.Contains);

        // Cheapest damage first.
        foreach (var attack in taxed.OrderByDescending(d => (double)Damage(d) / Toll(request, d)).ThenByDescending(Damage))
        {
            if (FreeDefender(ctx, request, attack.Attacker) is { } free)
            {
                chosen.Add(new AttackerDeclaration(attack.Attacker, free));
                continue;
            }
            if (refused) continue;
            var with = new CombatPlan([.. chosen, attack]);
            if (request.Unpayable(with) is null
                && Worth(ctx.Self, Damage(attack), Toll(request, attack), Generic(request.CostOf(with)), with))
                chosen.Add(attack);
        }

        var judged = new CombatPlan(chosen);
        return request.Check(judged) is null ? judged : request.Repair(judged);
    }

    public static BlockPlan Blocks(GameContext ctx, BlockPlan plan)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(plan);
        if (ctx.BlockDeclaration is not { } request || request.CostOf(plan) is null) return plan;
        var refused = request.Unpaid;
        var dying = request.Attackers.Sum(OpponentThreat.AttackDamage) >= ctx.Self.LifeTotal;
        var chosen = new List<BlockerDeclaration>();
        var taxed = new List<List<BlockerDeclaration>>();
        foreach (var blocker in plan.Blockers.GroupBy(b => b.Blocker))
        {
            var blocks = blocker.ToList();
            if (request.CostOf(new BlockPlan(blocks)) is null) chosen.AddRange(blocks);
            else if (!refused) taxed.Add(blocks);
        }

        foreach (var blocks in taxed.OrderByDescending(b => Prevents(b[0])))
        {
            var with = new BlockPlan([.. chosen, .. blocks]);
            if (request.Unpayable(with) is not null) continue;
            var toll = Generic(request.CostOf(new BlockPlan(blocks)));
            if (dying || Worth(ctx.Self, Prevents(blocks[0]), toll, Generic(request.CostOf(with))))
                chosen.AddRange(blocks);
        }

        var judged = new BlockPlan(chosen);
        return request.Check(judged) is null ? judged : request.Repair(judged);
    }

    private static int Toll(AttackRequest request, AttackerDeclaration attack) =>
        Generic(request.CostOf(new CombatPlan([attack])));

    private static int Generic(ManaCost? cost) => cost?.CheapestTotal ?? 0;

    private static int Damage(AttackerDeclaration attack) => OpponentThreat.AttackDamage(attack.Attacker);

    private static int Prevents(BlockerDeclaration block) => OpponentThreat.AttackDamage(block.Attacker);

    // An affordable part of the proposed attack can still be lethal when the whole team costs too much.
    private static List<AttackerDeclaration> Kills(AttackRequest request, CombatPlan plan,
        List<AttackerDeclaration> free, List<AttackerDeclaration> taxed)
    {
        var paid = new List<AttackerDeclaration>();
        foreach (var group in taxed.GroupBy(d => d.DefendingPlayerOrPlaneswalker))
        {
            if (group.Key is not Player player
                || plan.Attackers.Where(d => ReferenceEquals(d.DefendingPlayerOrPlaneswalker, player)).Sum(Damage) < player.LifeTotal)
                continue;
            var team = new List<AttackerDeclaration>();
            var damage = free.Where(d => ReferenceEquals(d.DefendingPlayerOrPlaneswalker, player)).Sum(Damage);
            foreach (var attack in group.OrderByDescending(Damage))
            {
                if (request.Unpayable(new CombatPlan([.. free, .. paid, .. team, attack])) is not null) continue;
                team.Add(attack);
                damage += Damage(attack);
            }
            if (damage >= player.LifeTotal) paid.AddRange(team);
        }
        return paid;
    }

    // CR 508.1b — another defender that asks nothing of this creature and has no untapped blocker that kills it and lives:
    // the biggest threat first, players before planeswalkers.
    private static object? FreeDefender(GameContext ctx, AttackRequest request, Permanent attacker)
    {
        if (OpponentThreat.AttackDamage(attacker) == 0) return null;
        var legal = request.DefendersFor(attacker);
        bool Free(object defender) => Toll(request, new AttackerDeclaration(attacker, defender)) == 0;
        foreach (var (opponent, _) in OpponentThreat.Rank(ctx, ctx.Self))
            if (legal.Contains(opponent) && Free(opponent) && !IsLostTo(attacker, opponent)) return opponent;
        return legal.FirstOrDefault(d => d is Permanent { Controller: { } controller }
            && !ReferenceEquals(controller, ctx.Self) && Free(d) && !IsLostTo(attacker, controller));
    }

    private static bool IsLostTo(Permanent attacker, Player defender) =>
        defender.Zones.Battlefield.GetCards().OfType<Permanent>().Any(blocker =>
            !blocker.IsTapped && blocker.IsEffectivelyCreature()
            && BlockLegality.CanBlock(blocker, attacker, null)
            && blocker.CombatDamagePower() >= attacker.GetEffectiveToughness()
            && attacker.CombatDamagePower() < blocker.GetEffectiveToughness());

    // Mana not spent is lost, so anything gained is worth it unless the payment is an instant the bot would no longer be
    // able to cast; then only when what is gained is at least what is paid.
    private static bool Worth(Player self, int gained, int toll, int total, CombatPlan? attack = null) =>
        gained > 0 && (gained >= toll || !CostsAnInstant(self, total, attack));

    private static bool CostsAnInstant(Player self, int toll, CombatPlan? attack)
    {
        var payment = new PaymentContext(self, self.Game?.Services.Effects);
        var after = attack is null ? ManaSpendContext.None : AttackRequest.SpendFor(attack);
        bool Payable(ManaCost cost, ManaSpendContext spend) =>
            Payment.IsPayable(TotalCost.OfMana(cost, spend, what: "casting"), payment);
        return self.Zones.Hand.GetCards().Any(card => IsInstantSpeed(card)
            && ManaCost.Parse(card.ManaCost ?? "") is var cost && cost.CheapestTotal > 0
            && Payable(cost, ManaSpendContext.None) && !Payable(cost.AddGenericCost(toll), after));
    }

    // CR 702.8 — an instant, or a card with flash.
    private static bool IsInstantSpeed(ICard card) =>
        CurrentCharacteristics.HasType(card, CardType.Instant)
        || card.Abilities.OfType<KeywordAbility>().Any(k => string.Equals(k.Keyword, "Flash", StringComparison.OrdinalIgnoreCase));
}
