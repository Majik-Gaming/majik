using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Public life at risk from the creatures in a proposed combat: their visible damage triggers (CR 510.2, 603.2c), and
/// damage to them that goes to their player instead (CR 614.9).</summary>
internal static class DamageEventCombatRisk
{
    internal static bool CanMatter(Player seat) =>
        seat.Game?.Services is { } services
        && (services.Triggers.HasCountedDamageListeners || services.Replacements.HasDamageRedirectionToAPlayer());

    /// <summary>The attack beats the last opponent although each untapped blocker stops the largest attacker it could.</summary>
    internal static bool WinsThroughBlocks(Player you, Player defender, IEnumerable<Permanent> attackers,
        IReadOnlyList<Permanent> blockers)
    {
        var ordered = attackers.OrderByDescending(attacker => attacker.CombatDamagePower()).ToList();
        var blocks = blockers.Sum(blocker => blocker.ActiveEffects is not { } layers ? 1
            : (int)Math.Min(ordered.Count, layers.BlockingCapacity(blocker) ?? ordered.Count));
        var open = 0;
        var stopped = 0;
        foreach (var attacker in ordered)
            if (stopped < blocks && blockers.Any(blocker => BlockLegality.CanBlock(blocker, attacker, null))) stopped++;
            else open += StandingDamageForecast.Combat(attacker, null, defender, attacker.CombatDamagePower());
        return KillsLastOpponent(you, defender, open);
    }

    internal static bool KillsLastOpponent(Player you, Player defender, int damage) =>
        damage >= defender.LifeTotal && defender.IsInGame && ContextOpponents.AreOpposed(you, defender)
        && you.Game is { } game && !ContextOpponents.Of(game.Players, you).Any(other => other != defender);

    /// <summary>Whether the triggers of this attacker and of those already sent could take the last life together: each
    /// attacker deals its damage where it costs the most, and each defender blocks where it costs the most.</summary>
    internal static bool KeepsAttackerHome(Player you, Permanent attacker, IReadOnlyList<Permanent> sent,
        IReadOnlyList<Permanent> defenders)
    {
        if (!CanMatter(you)) return false;
        var loss = MostDealt(attacker);
        foreach (var other in sent) loss += MostDealt(other);
        foreach (var blocker in defenders)
        {
            var most = MostTaken(blocker, attacker);
            foreach (var other in sent) most = Math.Max(most, MostTaken(blocker, other));
            loss += most;
        }
        return loss >= you.LifeTotal;

        int MostDealt(Permanent dealer)
        {
            var dealt = dealer.CombatDamagePower();
            var most = OnOpenAttack(you, dealer, dealt);
            foreach (var blocker in defenders)
                if (BlockLegality.CanBlock(blocker, dealer, null))
                    most = Math.Max(most, ForHit(you, dealer, blocker, BlockKeywordForecast.ForPair(dealer, blocker).AttackAssigned(dealer),
                        new(dealer, blocker)));
            return most;
        }

        int MostTaken(Permanent blocker, Permanent blocked) => BlockLegality.CanBlock(blocker, blocked, null)
            ? ForHit(you, blocker, blocked, BlockKeywordForecast.ForPair(blocked, blocker).BlockAssigned(blocker), new(blocked, blocker)) : 0;
    }

    /// <summary>The triggers of this block would take the last life, or draw more cards than the library holds (CR 704.5a–b).</summary>
    internal static bool BlockLoses(Player you, Permanent blocker, Permanent attacker) =>
        CanMatter(you) && (ForBlock(you, blocker, attacker) >= you.LifeTotal || DrawsOut(you, blocker, attacker));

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
            if (hit is { Amount: > 0 and var amount })
                taken += frame.Effect.CardsTakenFromLibrary(
                    new LibraryTakeProbe(you, blocker, 0, null, [], DrawsOnly: true) { TriggeringAmount = amount }, you);
        }
        return taken > you.Zones.Library.Count && you.Replacements?.SavesFromEmptyLibrary(you) != true;
    }

    internal static int ForBlock(Player you, Permanent blocker, Permanent attacker)
    {
        if (!CanMatter(you)) return 0;
        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        var pair = new DamageProposal(attacker, blocker);
        return ForHit(you, blocker, attacker, duel.BlockAssigned(blocker), pair)
            + ForHit(you, attacker, blocker, duel.AttackAssigned(attacker), pair);
    }

    /// <summary>The loss for damage that has already met its replacements.</summary>
    internal static int ForArrival(Player you, Permanent source, object recipient, int damage) =>
        damage > 0 && CanMatter(you) ? Loss(you, source, damage, receiving: false)
            + Received(you, source, recipient, damage) : 0;

    /// <summary>The loss for damage that is only assigned: every replacement counts, one that doubles it too (CR 614-616).</summary>
    internal static int ForHit(Player you, Permanent source, Permanent recipient, int assigned, DamageProposal? pair = null)
    {
        if (!CanMatter(you) || Dealt(you, source, recipient, assigned, pair) is not { Amount: > 0 } dealt) return 0;
        return Loss(you, source, dealt.Amount, receiving: false)
            + Received(you, source, dealt.Target, dealt.Amount);
    }

    // The damage may have been moved from a creature to its player (CR 614.9).
    private static int Received(Player you, Permanent source, object? recipient, int amount) => recipient switch
    {
        Permanent target => Loss(you, target, amount, receiving: true),
        Player player when player == you && !CombatAbilities.HasInfect(source) => amount,
        _ => 0,
    };

    private static DamageIntent? Dealt(Player you, Permanent source, Permanent recipient, int assigned, DamageProposal? pair)
    {
        if (assigned <= 0 || DamageFunnel.IntentFor(recipient, assigned, source, combat: true) is not { } intent) return null;
        var bus = you.Game?.Services.Replacements;
        return bus is null ? intent : bus.PreviewSingleDamage(intent, pair, greatest: true);
    }

    internal static int OnOpenAttack(Player you, Permanent source, int assigned) =>
        assigned > 0 && CanMatter(you) ? Loss(you, source, assigned, receiving: false) : 0;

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
