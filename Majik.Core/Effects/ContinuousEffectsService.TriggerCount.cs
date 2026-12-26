using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

public sealed partial class ContinuousEffectsService
{
    private static readonly CostSpellFilter InstantOrSorcery = new CostSpellFilter.Either(
        new CostSpellFilter.Type(CardType.Instant), new CostSpellFilter.Type(CardType.Sorcery), UsesAnd: false);

    /// <summary>CR 101.2, 603.2d, 603.7, 603.12 — how a rule changes an ordinary permanent ability's triggering.</summary>
    internal static (bool Denied, int Additional) TriggerCountFor(
        TriggeredAbility? ability, GameEvent cause, TriggerSourceAtMove source)
    {
        if (cause is not SpellCastOrCopiedEvent spell
            || ability is not { IsReflexive: false, Source: Permanent { Zone: ZoneType.Battlefield, ActiveEffects: { } effects } permanent }
            || ability is DelayedTriggeredAbility || source.Object != permanent.Ref
            || !ReferenceEquals(source.Controller, spell.Spell.Controller)) return default;

        var count = effects.CountCastOrCopyFirings(spell);
        // CR 114.4, 114.5: an emblem's ability is not one of the permanent that made the emblem.
        return count == default || permanent.HasAttachedAbility(ability) ? count : default;
    }

    private (bool Denied, int Additional) CountCastOrCopyFirings(SpellCastOrCopiedEvent cause)
    {
        var additional = 0;
        bool? matchesSpell = null;
        foreach (var effect in _effects)
        {
            if (effect is not DefinedStaticEffect { Anchor.Controller: { } controller }
                || !ReferenceEquals(controller, cause.Spell.Controller)
                || DefinedEffects.RuleOf(effect) is not RuleChange.TriggerCount
                {
                    Cause: TriggerCountCause.InstantOrSorceryCastOrCopy,
                    Source: TriggerCountSource.PermanentYouControl,
                } rule) continue;

            matchesSpell ??= Triggers.CastMatches(cause.Spell.Card, InstantOrSorcery);
            if (!matchesSpell.Value) break;
            if (!IsInForce(effect)) continue;

            if (rule.Change == TriggerCountChange.Deny) return (true, 0);
            additional++;
        }
        return (false, additional);
    }
}
