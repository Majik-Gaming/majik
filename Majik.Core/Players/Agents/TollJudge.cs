using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>A bot whose declarations are judged by <see cref="TollJudge"/>: it declares only what it will pay for, so it
/// agrees to the cost it is then asked (CR 508.1j, 509.1f).</summary>
internal interface ITollPayingAgent : IPlayerAgent;

/// <summary>
/// The bots' one judge of what a declaration costs (CR 508.1g-j, 509.1d-f). It takes the declaration a policy picked and
/// answers the one the bot will pay for: a taxed attacker goes to a defender who asks nothing, is paid for when that is
/// worth the mana, or stays home; a taxed block is made when it is worth the mana. No player is required to pay (CR 508.1d,
/// 509.1c), so leaving a creature out is always legal. Asked again about a declaration that was reversed for a cost not paid
/// (CR 732.1), it pays nothing, so no declaration is repeated. It reads the board and the bot's own hand only.
/// </summary>
public static class TollJudge
{
    public static CombatPlan Attacks(GameContext ctx, CombatPlan plan)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(plan);
        if (ctx.AttackDeclaration is not { } request || request.CostOf(plan) is null) return plan;
        var refused = request.Unpaid;
        var chosen = plan.Attackers.Where(d => Toll(request, d) == 0).ToList();
        var taxed = plan.Attackers.Where(d => Toll(request, d) > 0).ToList();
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
            if (request.Unpayable(with) is null && Worth(ctx.Self, Damage(attack), Toll(request, attack), Generic(request.CostOf(with))))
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

    private static int Generic(ManaCost? cost) => cost?.TotalValue ?? 0;

    private static int Damage(AttackerDeclaration attack) => OpponentThreat.AttackDamage(attack.Attacker);

    private static int Prevents(BlockerDeclaration block) => OpponentThreat.AttackDamage(block.Attacker);

    // The taxed attacks on a player the declaration would kill, where all of them can be paid for.
    private static List<AttackerDeclaration> Kills(AttackRequest request, CombatPlan plan,
        List<AttackerDeclaration> free, List<AttackerDeclaration> taxed)
    {
        var paid = new List<AttackerDeclaration>();
        foreach (var group in taxed.GroupBy(d => d.DefendingPlayerOrPlaneswalker))
        {
            if (group.Key is not Player player
                || plan.Attackers.Where(d => ReferenceEquals(d.DefendingPlayerOrPlaneswalker, player)).Sum(Damage) < player.LifeTotal)
                continue;
            if (request.Unpayable(new CombatPlan([.. free, .. paid, .. group])) is null) paid.AddRange(group);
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
    private static bool Worth(Player self, int gained, int toll, int total) =>
        gained > 0 && (gained >= toll || !CostsAnInstant(self, total));

    private static bool CostsAnInstant(Player self, int toll)
    {
        var payment = new PaymentContext(self, self.Game?.Services.Effects);
        bool Payable(ManaCost cost) =>
            Payment.IsPayable(TotalCost.OfMana(cost, ManaSpendContext.None, what: "casting"), payment);
        return self.Zones.Hand.GetCards().Any(card => IsInstantSpeed(card)
            && ManaCost.Parse(card.ManaCost ?? "") is var cost && cost.TotalValue > 0
            && Payable(cost) && !Payable(cost.AddGenericCost(toll)));
    }

    // CR 702.8 — an instant, or a card with flash.
    private static bool IsInstantSpeed(ICard card) =>
        CurrentTypes.HasType(card, CardType.Instant)
        || card.Abilities.OfType<KeywordAbility>().Any(k => string.Equals(k.Keyword, "Flash", StringComparison.OrdinalIgnoreCase));
}
