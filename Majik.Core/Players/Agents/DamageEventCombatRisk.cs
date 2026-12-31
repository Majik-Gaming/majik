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
            if (stopped < blocks && blockers.Any(blocker => BlockLegality.CanBlock(blocker, attacker, null)))
            {
                stopped++;
                continue;
            }
            var damage = attacker.CombatDamagePower();
            var hit = preview?.Invoke(attacker, defender, damage, attacker, null) ?? (defender, damage);
            if (hit.Item1 == defender) open += hit.Item2;
        }
        return KillsLastOpponent(you, defender, open);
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
        if (defending is not null && you.Game?.Services is { } services
            && (services.Triggers.HasWatchedDamage || services.Replacements.HasDamageRedirectionToAPlayer()))
        {
            var attack = ForecastOpenAttack(you, attacker, attacker.CombatDamagePower(), defending);
            if (attack.DestroysDealer || attack.Poison > 0 && attack.Poison + you.PoisonCounters >= Player.LethalPoisonCounters
                || attack.Board > 0 && attack.Board >= attacker.CombatDamagePower()
                || defenders.Any(blocker => BlockLegality.CanBlock(blocker, attacker, null)
                    && OfBlock(you, blocker, attacker).Poison is > 0 and var poison
                    && poison + you.PoisonCounters >= Player.LethalPoisonCounters)) return true;
        }
        var loss = MostDealt(you, attacker, defenders, defending);
        foreach (var other in sent) loss += MostDealt(you, other, defenders, defending);
        foreach (var blocker in defenders)
        {
            var most = MostTaken(you, blocker, attacker);
            foreach (var other in sent) most = Math.Max(most, MostTaken(you, blocker, other));
            loss += most;
        }
        return loss >= you.LifeTotal;

        static int MostDealt(Player seat, Permanent dealer, IReadOnlyList<Permanent> blockers, Player? defender)
        {
            var dealt = dealer.CombatDamagePower();
            var most = OnOpenAttack(seat, dealer, dealt, defender);
            foreach (var blocker in blockers)
                if (BlockLegality.CanBlock(blocker, dealer, null))
                    most = Math.Max(most, ForHit(seat, dealer, blocker, BlockKeywordForecast.ForPair(dealer, blocker).AttackAssigned(dealer),
                        new(dealer, blocker)));
            return most;
        }

        static int MostTaken(Player seat, Permanent blocker, Permanent blocked) => BlockLegality.CanBlock(blocker, blocked, null)
            ? ForHit(seat, blocker, blocked, BlockKeywordForecast.ForPair(blocked, blocker).BlockAssigned(blocker), new(blocked, blocker)) : 0;
    }

    /// <summary>The triggers of this block would take the last life, or draw more cards than the library holds (CR 704.5a–b),
    /// or its poison counters are lethal (CR 704.5c).</summary>
    internal static bool BlockLoses(Player you, Permanent blocker, Permanent attacker)
    {
        if (!CanMatter(you)) return false;
        var (life, poison) = OfBlock(you, blocker, attacker);
        return life >= you.LifeTotal || poison > 0 && poison + you.PoisonCounters >= Player.LethalPoisonCounters
            || DrawsOut(you, blocker, attacker);
    }

    /// <summary>The life and poison counters this block costs the player: from abilities that watch the damage, and from a hit
    /// that is moved to them, with infect, toxic and abilities that watch it connect (CR 120.3b, 120.3g, 614.9).</summary>
    private static (int Life, int Poison) OfBlock(Player you, Permanent blocker, Permanent attacker)
    {
        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        var dealt = OfHit(blocker, attacker, duel.BlockAssigned(blocker));
        var taken = OfHit(attacker, blocker, duel.AttackAssigned(attacker));
        return (dealt.Life + taken.Life, dealt.Poison + taken.Poison);

        (int Life, int Poison) OfHit(Permanent source, Permanent target, int assigned)
        {
            if (Dealt(you, source, target, assigned, new(attacker, blocker)) is not { Amount: > 0 } hit) return default;
            var watched = WatchedDamageValue.For(you, hit);
            return (ForArrival(you, source, hit.Target, hit.Amount) + watched.Life,
                MovedPoison(you, source, hit.Target, hit.Amount) + watched.Poison);
        }
    }

    /// <summary>The poison counters of one hit that has met its replacements and arrives at the player.</summary>
    internal static int MovedPoison(Player you, Permanent source, object? recipient, int damage) =>
        recipient == you ? OpponentThreat.HarmOf(source, damage, singleHit: true).Poison
            + CombatHitBlockValue.For(you, source, damage).Poison : 0;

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
