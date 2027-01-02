using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

/// <summary>Public life at risk from the creatures in a proposed combat: their visible damage triggers (CR 510.2, 603.2c), and
/// damage to them that goes to their player instead (CR 614.9).</summary>
internal static class DamageEventCombatRisk
{
    internal static bool CanMatter(Player seat) =>
        seat.Game?.Services is { } services
        && (services.Triggers is { HasCountedDamageListeners: true } or { HasWatchedDamage: true }
            || services.Replacements.HasDamageRedirectionToAPlayer());

    /// <summary>The attack beats the last opponent although each untapped blocker stops the largest attacker it could.</summary>
    internal static bool WinsThroughBlocks(Player you, Player defender, IEnumerable<Permanent> attackers,
        IReadOnlyList<Permanent> blockers) => KillsLastOpponent(you, defender, ThroughBlocks(you, defender, attackers, blockers));

    /// <summary>The attack beats this player, whoever else is left, although each untapped blocker stops the largest attacker
    /// it could (CR 704.5a).</summary>
    internal static bool DefeatsThroughBlocks(Player you, Player defender, IEnumerable<Permanent> attackers,
        IReadOnlyList<Permanent> blockers) => Defeats(you, defender, ThroughBlocks(you, defender, attackers, blockers));

    /// <summary>This much combat damage is the last of an opponent's life (CR 704.5a).</summary>
    internal static bool Defeats(Player you, Player defender, int damage) =>
        defender.IsInGame && damage >= defender.LifeTotal && ContextOpponents.AreOpposed(you, defender);

    private static int ThroughBlocks(Player you, Player defender, IEnumerable<Permanent> attackers,
        IReadOnlyList<Permanent> blockers)
    {
        var ordered = attackers.OrderByDescending(attacker => attacker.CombatDamagePower()).ToList();
        var blocks = blockers.Sum(blocker => blocker.ActiveEffects is not { } layers ? 1
            : (int)Math.Min(ordered.Count, layers.BlockingCapacity(blocker) ?? ordered.Count));
        var preview = StandingDamageForecast.Preview(you, _ => false, includeSpendable: true);
        var open = 0;
        var stopped = 0;
        foreach (var attacker in ordered)
        {
            if (stopped < blocks && Able(attacker, blockers).Count > 0)
            {
                stopped++;
                continue;
            }
            var damage = attacker.CombatDamagePower();
            var hit = preview?.Invoke(attacker, defender, damage, attacker, null) ?? (defender, damage);
            if (hit.Item1 == defender) open += hit.Item2;
        }
        return open;
    }

    internal static bool KillsLastOpponent(Player you, Player defender, int damage) =>
        damage >= defender.LifeTotal && defender.IsInGame && ContextOpponents.AreOpposed(you, defender)
        && you.Game is { } game && !ContextOpponents.Of(game.Players, you).Any(other => other != defender);

    /// <summary>Whether the triggers of this attacker and of those already sent could take the last life together: each
    /// attacker deals its damage where it costs the most, and each defender blocks where it costs the most.</summary>
    internal static bool KeepsAttackerHome(Player you, Permanent attacker, IReadOnlyList<Permanent> sent,
        IReadOnlyList<Permanent> defenders, Player? defending = null)
    {
        if (!CanMatter(you)) return false;
        if (you.Game?.Services.Triggers.HasWatchedSacrifice == true)
        {
            foreach (var blocker in Able(attacker, defenders))
                if (OfBlock(you, blocker, attacker) is { Sacrifice: > 0 } trade
                    && trade.Sacrifice > trade.AttackerGain) return true;
        }
        if (defending is not null && you.Game?.Services is { } services
            && (services.Triggers.HasWatchedDamage || services.Replacements.HasDamageRedirectionToAPlayer()))
        {
            var attack = ForecastOpenAttack(you, attacker, attacker.CombatDamagePower(), defending);
            if (attack.DestroysDealer || attack.Poison > 0 && attack.Poison + you.PoisonCounters >= Player.LethalPoisonCounters
                || attack.Board > 0 && attack.Board >= attacker.CombatDamagePower()
                    && attacker.CombatDamagePower() < defending.LifeTotal // a hit that beats a player is worth its price
                || Able(attacker, defenders).Any(blocker => OfBlock(you, blocker, attacker).Poison is > 0 and var poison
                    && poison + you.PoisonCounters >= Player.LethalPoisonCounters)) return true;
        }
        return MostLost(you, [new(attacker, defenders, defending), .. sent.Select(other => new Sent(other, defenders, defending))])
            >= you.LifeTotal;
    }

    private readonly record struct Sent(Permanent Attacker, IReadOnlyList<Permanent> Blockers, Player? Defending);

    /// <summary>The greatest loss of life of a whole attack: each attacker deals its damage where it costs the most, and each
    /// creature that can block it does so where that costs the most.</summary>
    private static int MostLost(Player you, IReadOnlyList<Sent> attacks)
    {
        var loss = 0;
        var taken = new Dictionary<Permanent, int>(ReferenceEqualityComparer.Instance);
        foreach (var (attacker, blockers, defending) in attacks)
        {
            var most = OnOpenAttack(you, attacker, attacker.CombatDamagePower(), defending);
            foreach (var blocker in Able(attacker, blockers))
            {
                var pair = new DamageProposal(attacker, blocker);
                var duel = BlockKeywordForecast.ForPair(attacker, blocker);
                most = Math.Max(most, ForHit(you, attacker, blocker, duel.AttackAssigned(attacker), pair));
                taken[blocker] = Math.Max(taken.GetValueOrDefault(blocker),
                    ForHit(you, blocker, attacker, duel.BlockAssigned(blocker), pair));
            }
            loss += most;
        }
        return loss + taken.Values.Sum();
    }

    // CR 509.1b, 702.111b: fewer creatures than the attacker asks for don't block it at all.
    private static IReadOnlyList<Permanent> Able(Permanent attacker, IReadOnlyList<Permanent> blockers)
    {
        var able = blockers.Where(blocker => BlockLegality.CanBlock(blocker, attacker, null)).ToList();
        return able.Count < CombatDeclarationRules.MinBlockers(attacker) ? [] : able;
    }

    /// <summary>Sends the creatures that must attack and that the plan leaves out or sends at the wrong player (CR 508.1d,
    /// 701.15b), each where its damage can cost the player least. Calls back the others that make the loss lethal with them.</summary>
    internal static CombatPlan WithRequired(AttackRequest request, CombatPlan plan) =>
        CanMatter(request.Attacker) ? AddRequired(request, plan) : plan;

    private static CombatPlan AddRequired(AttackRequest request, CombatPlan plan)
    {
        var you = request.Attacker;
        var added = request.MustAttack.Select(Required).OfType<AttackerDeclaration>().ToList();
        if (added.Count == 0) return plan;
        plan = plan with { Attackers = [.. plan.Attackers.Where(attack => added.All(other => other.Attacker != attack.Attacker))] };

        var forced = added.Select(Of).ToList();
        var kept = new List<AttackerDeclaration>();
        var voluntary = new List<Sent>();
        var saves = MostLost(you, forced) < you.LifeTotal && !Wins();
        foreach (var attack in plan.Attackers)
        {
            List<Sent> with = [.. voluntary, Of(attack)];
            if (saves && MostLost(you, [.. forced, .. with]) >= you.LifeTotal && MostLost(you, with) < you.LifeTotal) continue;
            voluntary = with;
            kept.Add(attack);
        }
        return plan with { Attackers = [.. kept, .. added] };

        // The attack the engine would have to add or turn elsewhere, or null when the plan obeys the requirement.
        AttackerDeclaration? Required(Permanent creature)
        {
            var defenders = request.DefendersFor(creature);
            var obeyed = request.RequirementsByDefender(creature, defenders);
            var free = defenders.Select((defender, i) => (Attack: new AttackerDeclaration(creature, defender), Obeyed: obeyed[i]))
                .Where(choice => request.CostOf(new CombatPlan([choice.Attack])) is null).ToList();
            if (free.Count == 0) return null;
            var most = free.Max(choice => choice.Obeyed);
            free.RemoveAll(choice => choice.Obeyed < most);
            return plan.Attackers.Any(attack => attack.Attacker == creature
                    && request.RequirementsObeyed(creature, attack.DefendingPlayerOrPlaneswalker) >= most)
                ? null : free.MinBy(choice => MostLost(you, [Of(choice.Attack)])).Attack;
        }

        Sent Of(AttackerDeclaration attack)
        {
            var defending = attack.DefendingPlayerOrPlaneswalker as Player;
            var blocking = defending ?? (attack.DefendingPlayerOrPlaneswalker as Permanent)?.Controller;
            return new(attack.Attacker, blocking is null ? [] : Untapped(blocking), defending);
        }

        bool Wins() => plan.Attackers.Select(attack => attack.DefendingPlayerOrPlaneswalker).OfType<Player>().Distinct().Any(defender =>
            WinsThroughBlocks(you, defender, plan.Attackers.Where(attack => attack.DefendingPlayerOrPlaneswalker == defender)
                .Select(attack => attack.Attacker), Untapped(defender)));

        static IReadOnlyList<Permanent> Untapped(Player player) => [.. player.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsEffectivelyCreature() && !card.IsTapped)];
    }

    /// <summary>The triggers of this block would take the last life, or draw more cards than the library holds (CR 704.5a–b),
    /// or its poison counters are lethal (CR 704.5c).</summary>
    internal static bool BlockLoses(Player you, Permanent blocker, Permanent attacker)
    {
        if (!CanMatter(you)) return false;
        var block = OfBlock(you, blocker, attacker);
        if (block.Life >= you.LifeTotal || block.Poison > 0 && block.Poison + you.PoisonCounters >= Player.LethalPoisonCounters
            || DrawsOut(you, blocker, attacker)) return true;
        // Only a sacrifice of this player's own is weighed here. Without one the ordinary judgment of a trade holds.
        if (block.Sacrifice <= Math.Max(0, block.BlockerGain)) return false;
        var open = ForecastOpenAttack(you, attacker, attacker.CombatDamagePower(), you);
        return open.Life < you.LifeTotal && open.Poison + you.PoisonCounters < Player.LethalPoisonCounters;
    }

    /// <summary>The life and poison counters this block costs the player: from abilities that watch the damage, and from a hit
    /// that is moved to them, with infect, toxic and abilities that watch it connect (CR 120.3b, 120.3g, 614.9).</summary>
    private static (int Life, int Poison, int Sacrifice, int AttackerGain, int BlockerGain) OfBlock(
        Player you, Permanent blocker, Permanent attacker)
    {
        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        var pair = new DamageProposal(attacker, blocker);
        var attack = Dealt(you, attacker, blocker, duel.AttackAssigned(attacker), pair);
        var block = Dealt(you, blocker, attacker, duel.BlockAssigned(blocker), pair);
        var killsBlocker = Fells(attack, blocker);
        var killsAttacker = Fells(block, attacker);
        var dealt = OfHit(blocker, block, killsBlocker ? blocker : null);
        var taken = OfHit(attacker, attack, killsAttacker ? attacker : null);
        // CR 510.2, 704.5g, 603.3. Lethal damage removes a creature before the triggers are stacked.
        // A destruction trigger also changes the trade, but its victim can still be sacrificed in response.
        var loseBlocker = killsBlocker || (taken.DestroysRecipient && attack?.Target == blocker);
        var loseAttacker = killsAttacker || (dealt.DestroysRecipient && block?.Target == attacker);
        var boardGain = (loseBlocker ? SacrificeTradePolicy.Value(blocker) : 0)
            - (loseAttacker ? SacrificeTradePolicy.Value(attacker) : 0);
        var blockerGain = Math.Max(0, attacker.CombatDamagePower() - taken.Life) - boardGain;
        return (dealt.Life + taken.Life, dealt.Poison + taken.Poison, dealt.Sacrifice + taken.Sacrifice, boardGain, blockerGain);

        static bool Fells(DamageIntent? damage, Permanent target) => damage is { Amount: > 0 } hit && hit.Target == target
            && TargetedDamageActivationPolicy.Fells(target, hit.Amount, hit.SourceInfo?.Deathtouch == true);

        (int Life, int Poison, int Sacrifice, bool DestroysRecipient) OfHit(Permanent source, DamageIntent? damage, Permanent? casualty)
        {
            if (damage is not { Amount: > 0 } hit) return default;
            var watched = WatchedDamageValue.For(you, hit, casualty);
            return (ForArrival(you, source, hit.Target, hit.Amount) + watched.Life,
                MovedPoison(you, source, hit.Target, hit.Amount) + watched.Poison, watched.Sacrifice, watched.DestroysRecipient);
        }
    }

    /// <summary>The poison counters of one hit that has met its replacements and arrives at the player.</summary>
    internal static int MovedPoison(Player you, Permanent source, object? recipient, int damage) =>
        recipient == you ? OpponentThreat.HarmOf(source, damage, singleHit: true).Poison
            + CombatHitBlockValue.FromCombatTriggers(you, source, damage).Poison : 0;

    private static bool DrawsOut(Player you, Permanent blocker, Permanent attacker)
    {
        var taken = 0;
        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        foreach (var ability in blocker.EffectiveAbilities)
        {
            if (ability is not TriggeredAbility { Controller: { } controller, Definition: { If: null, Optional: false } frame }
                || !ReferenceEquals(you, controller)) continue;
            var hit = frame.When switch
            {
                TriggerDef.DamageReceivedSelf => Dealt(you, attacker, blocker, duel.AttackAssigned(attacker), new(attacker, blocker)),
                TriggerDef.DamageDealtSelf => Dealt(you, blocker, attacker, duel.BlockAssigned(blocker), new(attacker, blocker)),
                _ => null,
            };
            if (hit is { Amount: > 0 and var amount }
                && (frame.When is not TriggerDef.DamageReceivedSelf || hit.Target == blocker))
                taken += frame.Effect.CardsTakenFromLibrary(
                    new LibraryTakeProbe(you, blocker, 0, null, [], DrawsOnly: true) { TriggeringAmount = amount }, you);
        }
        return taken > you.Zones.Library.Count && you.Replacements?.SavesFromEmptyLibrary(you) != true;
    }

    internal static int ForBlock(Player you, Permanent blocker, Permanent attacker) =>
        CanMatter(you) ? OfBlock(you, blocker, attacker).Life : 0;

    /// <summary>The loss for damage that has already met its replacements.</summary>
    internal static int ForArrival(Player you, Permanent source, object? recipient, int damage) =>
        damage > 0 && CanMatter(you) ? Loss(you, source, damage, receiving: false)
            + Received(you, source, recipient, damage) : 0;

    /// <summary>The loss for damage that is only assigned: every replacement counts, one that doubles it too (CR 614-616).</summary>
    internal static int ForHit(Player you, Permanent source, Permanent recipient, int assigned,
        DamageProposal? pair = null, Permanent? attacking = null)
    {
        if (attacking is not null) pair ??= new DamageProposal(attacking, attacking == source ? recipient : source);
        if (!CanMatter(you) || Dealt(you, source, recipient, assigned, pair) is not { Amount: > 0 } dealt) return 0;
        return ForArrival(you, source, dealt.Target, dealt.Amount) + WatchedDamageValue.For(you, dealt).Life;
    }

    // The damage may have been moved from a creature to its player (CR 614.9).
    private static int Received(Player you, Permanent source, object? recipient, int amount) => recipient switch
    {
        Permanent target => Loss(you, target, amount, receiving: true),
        Player player when player == you && !CombatAbilities.HasInfect(source) => amount,
        _ => 0,
    };

    private static DamageIntent? Dealt(Player you, Permanent source, object recipient, int assigned, DamageProposal? pair)
    {
        if (assigned <= 0 || DamageFunnel.IntentFor(recipient, assigned, source, combat: true) is not { } intent) return null;
        return you.Replacements is { } bus ? bus.PreviewSingleDamage(intent, pair, greatest: true) : intent;
    }

    internal static int OnOpenAttack(Player you, Permanent source, int assigned, Player? defending = null) =>
        ForecastOpenAttack(you, source, assigned, defending).Life;

    internal static WatchedDamageValue.Cost ForecastOpenAttack(Player you, Permanent source, int assigned, Player? defending)
    {
        if (assigned <= 0 || !CanMatter(you)) return default;
        if (defending is null) return new(Loss(you, source, assigned, receiving: false), false);
        if (Dealt(you, source, defending, assigned, new(source, null)) is not { Amount: > 0 } dealt) return default;
        var life = ForArrival(you, source, dealt.Target, dealt.Amount);
        var cost = WatchedDamageValue.For(you, dealt);
        return cost with
        {
            Life = life + cost.Life,
            Poison = cost.Poison + MovedPoison(you, source, dealt.Target, dealt.Amount),
            DestroysDealer = cost.DestroysDealer && !IndestructibleGrantRegistry.HasGrantedIndestructible(source),
        };
    }

    private static int Loss(Player you, Permanent bearer, int amount, bool receiving)
    {
        var loss = 0;
        foreach (var ability in bearer.EffectiveAbilities)
        {
            if (ability is not TriggeredAbility { Controller: { } controller, Definition: { If: null } frame }
                || (receiving ? frame.When is not TriggerDef.DamageReceivedSelf : frame.When is not TriggerDef.DamageDealtSelf))
                continue;
            if (frame.Effect is EffectDef.DealDamage { Players: DamagedPlayers.Each, Amount: QuantityDef.TriggeringEventAmount }
                || ReferenceEquals(you, controller) && frame.Effect is
                    (EffectDef.LoseLife { Who: LifeLosers.You, Amount: QuantityDef.TriggeringEventAmount }
                    or EffectDef.DealDamage { Players: DamagedPlayers.You, Amount: QuantityDef.TriggeringEventAmount }))
                loss += amount;
            if (receiving && ContextOpponents.AreOpposed(you, controller) && frame is
                { Effect: EffectDef.DealDamage { Amount: QuantityDef.TriggeringEventAmount { Kind: TriggerAmountKind.DamageReceived } },
                  Targets: [var target] } && SourceDamagePhrase.MayBeAPlayer(target))
                loss += amount;
        }
        return loss;
    }
}
