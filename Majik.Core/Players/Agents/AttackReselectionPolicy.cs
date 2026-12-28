using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>
/// What both bots do with an attack they may move (CR 508.7). An attacker aimed at the bot or its planeswalker goes to
/// the opponent who is the greatest threat; with no other opponent it goes between the bot and its planeswalker when that
/// saves one of them. The bot's own attacker goes to a player with fewer untapped creatures. Any other attack is left
/// where it is. Public information only: boards and life totals.
/// </summary>
public static class AttackReselectionPolicy
{
    private const double SavesTheBot = 1000;

    /// <summary>Use the allowed slots for attacks worth moving, filling any required picks first.</summary>
    public static bool TryAim(GameContext? ctx, TargetRequest request, out IReadOnlyList<object> picks)
    {
        ArgumentNullException.ThrowIfNull(request);
        picks = [];
        if (ctx?.Self is not { Game.Combat: { } combat } self || request.Effect is not EffectDef.ReselectAttack) return false;
        var choices = AttackReselection.Choices(combat);
        long? incoming = null;
        long Incoming() => incoming ??= DamageAimedAt(self, combat);
        picks = request.LegalCandidates
            .Select(c => (Candidate: c, Worth: c is Permanent p && combat.IsAttacking(p)
                ? Best(self, p, combat.DefenderOf(p), choices, Incoming)?.Worth ?? 0 : 0))
            .OrderByDescending(c => c.Worth)
            .Take(request.MaxTargets)
            .Where((c, index) => index < request.MinTargets || c.Worth > 0)
            .Select(c => c.Candidate).ToList();
        return true;
    }

    /// <summary>The answer to "what is it attacking": empty to leave it.</summary>
    public static bool TryChoose(GameContext? ctx, ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        answer = [];
        if (request.Reselects is not { } asked || ctx?.Self is not { Game.Combat: { } combat } self) return false;
        if (Best(self, asked.Attacker, asked.Current, request.Candidates, () => DamageAimedAt(self, combat)) is { } best)
            answer = [best.To];
        return true;
    }

    private static (object To, double Worth)? Best(Player self, Permanent attacker, object? current,
        IReadOnlyList<object> choices, Func<long> incoming)
    {
        var damage = attacker.CombatDamagePower();
        if (damage <= 0) return null;
        var defending = CreatureAttacksEvent.DefendingPlayerOf(current);
        if (attacker.Controller != self)
        {
            if (defending != self) return null;
            var theirs = choices.Where(c => CreatureAttacksEvent.DefendingPlayerOf(c) != self)
                .OrderByDescending(c => c is Player player ? 1 + OpponentThreat.Score(self, player) : 0)
                .FirstOrDefault();
            if (theirs is not null) return (theirs, SavesTheBot + damage);
            return Between(self, current, damage, choices, incoming());
        }

        // Ordered by what the move is worth, never by seat.
        var others = choices.Where(c => c is Player other && other != defending).ToList();
        var open = others.Where(c => damage >= ((Player)c).LifeTotal && Blockers((Player)c) == 0)
            .OrderByDescending(c => OpponentThreat.Score(self, (Player)c)).FirstOrDefault();
        if (open is not null) return (open, SavesTheBot + damage);
        if (current is not null and not Player) return null;
        var blockers = current is Player attacked ? Blockers(attacked) : int.MaxValue;
        var weaker = others.Where(c => Blockers((Player)c) < blockers)
            .OrderBy(c => Blockers((Player)c)).ThenByDescending(c => OpponentThreat.Score(self, (Player)c))
            .FirstOrDefault();
        return weaker is null ? null : (weaker, damage);
    }

    // No other player to send it to: the bot takes the damage to keep a planeswalker it would lose, or gives up a
    // planeswalker to stay alive.
    private static (object To, double Worth)? Between(Player self, object? current, int damage, IReadOnlyList<object> choices,
        long incoming)
    {
        if (current is Permanent walker)
            return damage >= walker.GetEffectiveLoyalty() && self.LifeTotal > Math.Max(incoming + damage, 2L * damage)
                && choices.Contains(self)
                ? (self, damage) : null;
        if (incoming < self.LifeTotal) return null;
        return choices.OfType<Permanent>().FirstOrDefault(p => p.Controller == self && p.IsEffectivePlaneswalker()) is { } own
            ? (own, SavesTheBot + damage) : null;
    }

    // Use the current combat assignments so the next choice accounts for attacks moved by the first.
    private static long DamageAimedAt(Player self, CombatState combat)
    {
        var direct = combat.AttackRecords.Where(attack => attack.Target.IsPlayer && attack.Target.DefendingPlayer == self.Id)
            .Select(attack => attack.Attacker).ToHashSet();
        if (direct.Count == 0) return 0;
        return combat.AttackingPlayer.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsPresentOnBattlefield && direct.Contains(card.Ref))
            .Sum(card => (long)card.CombatDamagePower());
    }

    private static int Blockers(Player player) =>
        player.Zones.Battlefield.CardsView.Count(c => c is Permanent { IsPresentOnBattlefield: true, IsTapped: false } p && p.IsEffectivelyCreature());
}
