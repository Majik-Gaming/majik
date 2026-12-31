using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Public life at risk from the visible triggered abilities of creatures in a proposed combat (CR 510.2, 603.2c).</summary>
internal static class DamageEventCombatRisk
{
    internal static bool CanMatter(Player seat) =>
        seat.Game?.Services.Triggers.HasCountedDamageListeners == true;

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
                    most = Math.Max(most, ForArrival(you, dealer, blocker, BlockKeywordForecast.ForPair(dealer, blocker).AttackDamage(dealer)));
            return most;
        }

        int MostTaken(Permanent blocker, Permanent blocked) => BlockLegality.CanBlock(blocker, blocked, null)
            ? ForArrival(you, blocker, blocked, BlockKeywordForecast.BlockerDamage(blocker, blocked)) : 0;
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
                TriggerDef.DamageReceivedSelf => duel.AttackDamage(attacker),
                TriggerDef.DamageDealtSelf => duel.BlockDamage(blocker),
                _ => 0,
            };
            if (hit > 0)
                taken += frame.Effect.CardsTakenFromLibrary(
                    new LibraryTakeProbe(you, blocker, 0, null, [], DrawsOnly: true) { TriggeringAmount = hit }, you);
        }
        return taken > you.Zones.Library.Count && you.Replacements?.SavesFromEmptyLibrary(you) != true;
    }

    internal static int ForBlock(Player you, Permanent blocker, Permanent attacker)
    {
        if (!CanMatter(you)) return 0;
        var duel = BlockKeywordForecast.ForPair(attacker, blocker);
        return ForArrival(you, blocker, attacker, duel.BlockDamage(blocker))
            + ForArrival(you, attacker, blocker, duel.AttackDamage(attacker));
    }

    internal static int ForArrival(Player you, Permanent source, object recipient, int damage) =>
        damage > 0 && CanMatter(you) ? Loss(you, source, damage, receiving: false)
            + (recipient is Permanent target ? Loss(you, target, damage, receiving: true) : 0) : 0;

    internal static int ForHit(Player you, Permanent source, Permanent recipient, int assigned)
    {
        if (!CanMatter(you) || Dealt(you, source, recipient, assigned) is not { Amount: > 0, Target: Permanent hit } dealt) return 0;
        return Loss(you, source, dealt.Amount, receiving: false) + Loss(you, hit, dealt.Amount, receiving: true);
    }

    private static DamageIntent? Dealt(Player you, Permanent source, Permanent recipient, int assigned)
    {
        if (assigned <= 0 || DamageFunnel.IntentFor(recipient, assigned, source, combat: true) is not { } intent) return null;
        var bus = you.Game?.Services.Replacements;
        return bus?.Has<DamageIntent>() == true ? bus.PreviewDamageSequence(greatest: true)(intent) : intent;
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
