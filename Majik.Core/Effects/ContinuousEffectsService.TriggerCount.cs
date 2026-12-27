using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    private static readonly CostSpellFilter InstantOrSorcery = new CostSpellFilter.Either(
        new CostSpellFilter.Type(CardType.Instant), new CostSpellFilter.Type(CardType.Sorcery), UsesAnd: false);

    private List<(DefinedStaticEffect Effect, RuleChange.TriggerCount Rule)>? _triggerCountRules;

    internal bool HasTriggerCountRules => _triggerCountRules is { Count: > 0 };

    private void NoteTriggerCountRule(ContinuousEffect effect)
    {
        if (effect is not DefinedStaticEffect ruleEffect || DefinedEffects.RuleOf(effect) is not RuleChange.TriggerCount rule)
            return;

        // CR 101.2. A prohibition wins before any addition is retained for a grouped event.
        var rules = _triggerCountRules ??= [];
        if (rule.Change == TriggerCountChange.Deny) rules.Insert(0, (ruleEffect, rule));
        else rules.Add((ruleEffect, rule));
    }

    private void ForgetTriggerCountRule(ContinuousEffect effect)
    {
        if (_triggerCountRules is { Count: > 0 } rules && effect is DefinedStaticEffect ruleEffect
            && DefinedEffects.RuleOf(effect) is RuleChange.TriggerCount rule)
            rules.Remove((ruleEffect, rule));
    }

    /// <summary>CR 101.2, 603.2d, 603.7, 603.12: how a rule changes an ordinary permanent ability's triggering.</summary>
    internal static (bool Denied, int Additional) TriggerCountFor(
        TriggeredAbility? ability, GameEvent cause, TriggerSourceAtMove source, bool lookingBack = false)
    {
        if (ability is not
            {
                IsReflexive: false,
                Source: Permanent { Zone: ZoneType.Battlefield, ActiveEffects: { _triggerCountRules: { Count: > 0 } rules } effects } permanent
            }
            || ability is DelayedTriggeredAbility || source.Object != permanent.Ref || source.Controller is not { } controller)
            return default;

        var spell = cause as SpellCastOrCopiedEvent;
        var move = cause as CardMovedEvent ?? (cause as PermanentSacrificedEvent)?.Move;
        if (spell is null && move is not { IsReversal: false, LeavesBattlefield: true }
            && (lookingBack || move is not { IsReversal: false, ToZone: ZoneType.Battlefield }
                || move.FromZone == ZoneType.Battlefield)) return default;

        // CR 114.4, 114.5. An emblem's ability is not one of the permanent that made the emblem.
        if (!permanent.HasAttachedAbility(ability)) return default;
        var group = ability.Condition is IBatchedTriggerCondition ? move?.Simultaneous : null;
        var additional = 0;
        bool? matchesSpell = null;
        foreach (var (effect, rule) in rules)
        {
            if (rule.Source != TriggerCountSource.PermanentYouControl || !ReferenceEquals(controller, effect.Anchor.Controller))
                continue;

            var matches = rule.Cause switch
            {
                TriggerCountCause.InstantOrSorceryCastOrCopy when spell is not null
                    => (matchesSpell ??= ReferenceEquals(controller, spell.Spell.Controller)
                        && Triggers.CastMatches(spell.Spell.Card, InstantOrSorcery)),
                TriggerCountCause.BattlefieldMove battlefield when move is not null => MatchesMove(battlefield, move, controller),
                _ => false,
            };
            if (!matches || !effects.IsInForce(effect)) continue;
            if (rule.Change == TriggerCountChange.Deny) return (true, 0);

            if (group is null) additional++;
            else group.AddTriggerCountRule(ability, effect);
        }
        return (false, additional);
    }

    /// <summary>Additional firings for a repeatable landfall on a future ordinary land drop.</summary>
    internal int AdditionalLandfallRules(Player player)
    {
        if (_triggerCountRules is not { Count: > 0 } rules) return 0;
        var count = 0;
        foreach (var (effect, rule) in rules)
        {
            if (rule is not { Cause: TriggerCountCause.BattlefieldMove { MatchesOrdinaryLand: true },
                    Source: TriggerCountSource.PermanentYouControl }
                || !ReferenceEquals(effect.Anchor.Controller, player) || !IsInForce(effect)) continue;
            if (rule.Change == TriggerCountChange.Deny) return 0;
            count++;
        }
        return count;
    }

    private static bool MatchesMove(TriggerCountCause.BattlefieldMove rule, CardMovedEvent move, Player controller)
    {
        if (move.LeavesBattlefield)
        {
            // CR 603.10a. Look-back triggers are matched while everything is still on the battlefield.
            // A trigger written "from anywhere" can instead see the departure on the new board (CR 603.6c).
            return rule.IncludesDeparture && MatchesPlayer(rule.Whose, move.LkiController, controller)
                && MatchesObject(rule.Objects, move.DepartedCard, move);
        }

        // CR 603.6a, 613.1. The entrant's types and controller are those on the settled battlefield.
        return move.FromZone != ZoneType.Battlefield && move.ToZone == ZoneType.Battlefield
            && move.ArrivedCard is Permanent { Zone: ZoneType.Battlefield } entrant
            && MatchesPlayer(rule.Whose, entrant.Controller, controller)
            && MatchesObject(rule.Objects, entrant);
    }

    private static bool MatchesPlayer(TriggerPlayer whose, Player? actual, Player controller) => whose switch
    {
        TriggerPlayer.You => ReferenceEquals(actual, controller),
        TriggerPlayer.AnOpponent => ContextOpponents.AreOpposed(controller, actual),
        _ => true,
    };

    private static bool MatchesObject(TriggerCountObjects objects, ICard card, CardMovedEvent? departure = null) =>
        (objects & TriggerCountObjects.Permanent) != 0
        || (objects & TriggerCountObjects.Land) != 0 && HasType(CardType.Land, card, departure)
        || (objects & TriggerCountObjects.Artifact) != 0 && HasType(CardType.Artifact, card, departure)
        || (objects & TriggerCountObjects.Creature) != 0 && HasType(CardType.Creature, card, departure)
        || (objects & TriggerCountObjects.Bird) != 0
            && (departure?.LkiHasSubtype(CardSubtype.Bird) ?? CurrentCharacteristics.HasSubtype(card, CardSubtype.Bird))
        || (objects & TriggerCountObjects.Legendary) != 0
            && (departure?.Departed?.DamageCharacteristics is { } last
                ? last.Supertypes.Contains(CardSupertype.Legendary)
                : CurrentCharacteristics.HasSupertype(card, CardSupertype.Legendary));

    private static bool HasType(CardType type, ICard card, CardMovedEvent? departure) =>
        departure?.LkiHasType(type) ?? CurrentCharacteristics.HasType(card, type);
}
