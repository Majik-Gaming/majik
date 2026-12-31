using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Immediate pressure and risk before combat damage (CR 508.2, 603.3, 704.5).</summary>
internal sealed class WatchedAttackValue : CombatForecastRule
{
    internal static WatchedAttackValue Instance { get; } = new();

    internal override bool IncludesOptional(EffectDef effect) => effect is EffectDef.Draw;

    internal override void Project(Permanent attacker, object attacked, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally)
    {
        if (trigger.Source is not Permanent { Controller: { } controller } source
            || trigger.Definition is not { When: TriggerDef.ObjectAttacks when } frame
            || !when.Matches(attacker, attacked, source, controller, ref matches)) return;
        var defends = CreatureAttacksEvent.DefendingPlayerOf(attacked);
        Add(frame.Effect, ref tally);

        void Add(EffectDef effect, ref CombatForecastTally value)
        {
            if (effect is EffectDef.Sequence sequence && sequence.GetType() == typeof(EffectDef.Sequence))
            {
                foreach (var step in sequence.Steps) Add(step, ref value);
                return;
            }
            switch (effect)
            {
                case EffectDef.Draw { Count: QuantityDef.Fixed { Value: > 0 } draw }:
                    value.InstructionValue += ControllerValue(SequenceWorth.DrawValue(controller, draw.Value));
                    return;
                case EffectDef.CreatePredefinedTokens { Count: QuantityDef.Fixed { Value: > 0 } count, Creator: null } tokens:
                    value.InstructionValue += ControllerValue(PredefinedTokensWorth.Of(tokens.Token, count.Value,
                        controller.Zones.Library.Count, givesUp: null));
                    return;
                case EffectDef.GainLife { Amount: QuantityDef.Fixed { Value: > 0 } gain } life
                    when Recipient(life.Who) is { } recipient:
                    value.InstructionValue += LifeGainRiderPolicy.Worth(actor, recipient, gain.Value);
                    return;
                case EffectDef.Mill { Count: QuantityDef.Fixed { Value: > 0 } count } mill
                    when Recipient(mill.Who) is { } recipient:
                    value.InstructionValue += MillWorth.For(actor, recipient, count.Value);
                    return;
            }
            if (effect is EffectDef.LoseLife { Amount: QuantityDef.Fixed { Value: > 0 } loss } lose)
            {
                if (Names(actor, lose.Who) && actor.Replacements?.Prohibits(new LifeLossIntent(actor, loss.Value)) != true)
                    value.LifeCost += loss.Value;
                if (defends is { } player && player != actor && Names(player, lose.Who)
                    && player.Replacements?.Prohibits(new LifeLossIntent(player, loss.Value)) != true)
                    value.DefenderPressure += loss.Value;
                return;
            }
            if (effect is not EffectDef.DealDamage { Amount: QuantityDef.Fixed { Value: > 0 } amount } damage) return;
            var namedPlayer = when.Against == TriggerDef.AttackedSide.Opponent ? defends : null;
            var dealer = damage.Dealer is { } dealerSelector
                ? dealerSelector.CombatForecastObject(attacker, attacked, namedPlayer) as Permanent
                : source;
            var damageRecipient = damage.Recipient is { } selector
                ? selector.CombatForecastObject(attacker, attacked, namedPlayer)
                : damage.Players switch
                {
                    DamagedPlayers.DefendingPlayer => defends,
                    DamagedPlayers.You => controller,
                    _ => null,
                };
            if (dealer is null || damageRecipient is null || DamageFunnel.IntentFor(damageRecipient, amount.Value, dealer, combat: false) is not { } hit)
                return;
            var bus = actor.Game?.Services.Replacements;
            var dealt = bus?.Has<DamageIntent>() == true ? bus.PreviewDamageSequence(greatest: damageRecipient == actor)(hit) : hit;
            if (dealt is not { Amount: > 0 }) return;
            if (dealt.TargetCreature == attacker)
            {
                value.SubjectDamage += dealt.Amount;
                value.Deathtouch |= CombatAbilities.HasDeathtouch(dealer);
            }
            else if (dealt.TargetPlayer is { } seat
                && seat.Replacements?.Prohibits(new LifeLossIntent(seat, dealt.Amount)) != true)
            {
                if (seat == actor) value.LifeCost += dealt.Amount;
                else if (seat == defends) value.DefenderPressure += dealt.Amount;
            }
        }

        int ControllerValue(int worth) => ContextOpponents.AreOpposed(actor, controller) ? -worth : worth;

        Player? Recipient(Drawers? who) => who switch
        {
            null or Drawers.You => controller,
            Drawers.ObjectController => attacker.Controller,
            Drawers.DefendingPlayer => defends,
            Drawers.TriggeringPlayer when when.Against == TriggerDef.AttackedSide.Opponent => defends,
            _ => null,
        };

        bool Names(Player player, LifeLosers who) => who switch
        {
            LifeLosers.You => player == controller,
            LifeLosers.ItsController or LifeLosers.ThatCreaturesController => player == attacker.Controller,
            LifeLosers.DefendingPlayer => player == defends,
            LifeLosers.ThatPlayer => when.Against == TriggerDef.AttackedSide.Opponent && player == defends,
            LifeLosers.EachOpponent => ContextOpponents.AreOpposed(controller, player),
            LifeLosers.EachPlayer => true,
            _ => false,
        };
    }
}
