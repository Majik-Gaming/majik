using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>Public life at risk from the visible triggered abilities of creatures in a proposed combat (CR 510.2, 603.2c).</summary>
internal static class DamageEventCombatRisk
{
    internal static bool CanMatter(Player seat) =>
        seat.Game?.Services.Triggers.HasCountedDamageListeners == true;

    internal static bool KillsLastOpponent(Player you, Player defender, int damage) =>
        damage >= defender.LifeTotal && !defender.HasLost && ContextOpponents.AreOpposed(you, defender)
        && !GamePlayersRegistry.OpponentsOf(you).Any(other => !other.HasLost && other != defender);

    internal static bool KeepsAttackerHome(Player you, Permanent attacker, IReadOnlyList<Permanent> defenders)
    {
        if (!CanMatter(you)) return false;
        var dealt = attacker.CombatDamagePower();
        if (OnOpenAttack(you, attacker, dealt) >= you.LifeTotal) return true;
        foreach (var blocker in defenders)
            if (BlockLegality.CanBlock(blocker, attacker, null)
                && ForHit(you, attacker, blocker, dealt) + ForHit(you, blocker, attacker,
                    BlockKeywordForecast.BlockerDamage(blocker, attacker)) >= you.LifeTotal)
                return true;
        return false;
    }

    internal static int ForBlock(Player you, Permanent blocker, Permanent attacker) =>
        ForHit(you, blocker, attacker, BlockKeywordForecast.BlockerDamage(blocker, attacker))
        + ForHit(you, attacker, blocker, attacker.CombatDamagePower());

    internal static int ForHit(Player you, Permanent source, Permanent recipient, int assigned)
    {
        if (assigned <= 0 || !CanMatter(you) || DamageFunnel.IntentFor(recipient, assigned, source, combat: true) is not { } intent)
            return 0;
        var bus = you.Game?.Services.Replacements;
        var dealt = bus?.Has<DamageIntent>() == true ? bus.PreviewDamageSequence(greatest: true)(intent) : intent;
        if (dealt is not { Amount: > 0, Target: Permanent hit }) return 0;
        return Loss(you, source, dealt.Amount, receiving: false) + Loss(you, hit, dealt.Amount, receiving: true);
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
