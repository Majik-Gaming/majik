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

    /// <summary>The instructions that happen one after another (CR 608.2c), each weighed by itself; null for a single one.</summary>
    internal static Seq<EffectDef>? StepsOf(EffectDef effect) => effect is EffectDef.Instructions
        || effect.GetType() == typeof(EffectDef.Sequence) ? ((EffectDef.Sequence)effect).Steps : null;

    internal override bool IncludesOptional(EffectDef effect) => effect is EffectDef.Draw;

    internal override void Project(Permanent attacker, object attacked, TriggeredAbility trigger, Player actor,
        ref WatchedSubjectMatches matches, ref CombatForecastTally tally)
    {
        if (trigger.Source is not Permanent { Controller: { } controller } source
            || trigger.Definition is not { When: TriggerDef.ObjectAttacks when } frame
            || !when.Matches(attacker, attacked, source, controller, ref matches)) return;
        var defends = CreatureAttacksEvent.DefendingPlayerOf(attacked);
        var namedPlayer = when.Against == TriggerDef.AttackedSide.Opponent ? defends : null;
        var instructionWorth = new AttackInstructionWorth(actor, controller, attacker.Controller, defends, namedPlayer);
        Weigh(frame.Effect, instructionWorth, source, attacker, attacked, ref tally);
    }

    /// <summary>Adds what one instruction, with all its steps, does before combat damage. <paramref name="attacker"/> is the
    /// named creature, when the trigger names one.</summary>
    internal static void Weigh(EffectDef frame, in AttackInstructionWorth instructionWorth, Permanent source,
        Permanent? attacker, object? attacked, ref CombatForecastTally tally,
        IReadOnlyList<AttackerDeclaration>? declaration = null)
    {
        var (actor, controller, _, defends, namedPlayer, _, _) = instructionWorth;
        var worth = instructionWorth;
        Add(frame, ref tally);

        void Add(EffectDef effect, ref CombatForecastTally value)
        {
            if (StepsOf(effect) is { } steps)
            {
                foreach (var step in steps) Add(step, ref value);
                return;
            }
            value.InstructionValue += effect.AttackInstructionValue(worth);
            if (effect.AttackInstructionUntaps(source, attacker) is { } untapped
                && (untapped == attacker || declaration?.Any(attack => attack.Attacker == untapped) == true))
                (value.UntappedAttackers ??= []).Add(untapped);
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
            if (damage.Players == DamagedPlayers.Opponents)
            {
                if (ContextOpponents.AreOpposed(controller, actor)) Hit(actor, ref value);
                if (defends is not null && defends != actor && ContextOpponents.AreOpposed(controller, defends)) Hit(defends, ref value);
            }
            else if (damageRecipient is not null) Hit(damageRecipient, ref value);

            void Hit(object recipient, ref CombatForecastTally value)
            {
                if (dealer is null || DamageFunnel.IntentFor(recipient, amount.Value, dealer, combat: false) is not { } hit) return;
                var bus = actor.Game?.Services.Replacements;
                var dealt = bus?.MayReplaceDamageTo(hit.Target) == true ? bus.PreviewDamageSequence(greatest: recipient == actor)(hit) : hit;
                if (dealt is not { Amount: > 0 }) return;
                if (attacker is not null && dealt.TargetCreature == attacker)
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
        }

        bool Names(Player player, LifeLosers who) => who switch
        {
            LifeLosers.You => player == controller,
            LifeLosers.ItsController or LifeLosers.ThatCreaturesController => player == attacker?.Controller,
            LifeLosers.DefendingPlayer => player == defends,
            LifeLosers.ThatPlayer => player == namedPlayer,
            LifeLosers.EachOpponent => ContextOpponents.AreOpposed(controller, player),
            LifeLosers.EachPlayer => true,
            _ => false,
        };
    }
}
