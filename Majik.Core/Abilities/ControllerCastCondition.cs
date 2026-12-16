using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Abilities;

/// <summary>A controller's cast trigger whose card filter is also readable before announcing the spell.</summary>
internal sealed record ControllerCastCondition(Player BuiltFor, ControllerCastCondition.Kind Filter = ControllerCastCondition.Kind.Any,
    ManaColor? Color = null) : ITriggerCondition
{
    internal enum Kind { Any, Noncreature, InstantOrSorcery }

    public Type EventType => typeof(SpellCastEvent);

    public bool Matches(GameEvent e, ITriggeredAbility ability) =>
        e is SpellCastEvent cast && Accepts(cast.Spell.Card, cast.Spell.Controller, ability);

    internal bool Accepts(ICard card, Player caster, ITriggeredAbility ability) =>
        ReferenceEquals(caster, Triggers.You(ability, BuiltFor))
        && (Color is null || CardColors.GetColors(card).Contains(Color.Value))
        && Filter switch
        {
            Kind.Any => true,
            Kind.Noncreature => !CurrentTypes.HasType(card, CardType.Creature),
            Kind.InstantOrSorcery => CurrentTypes.HasType(card, CardType.Instant) || CurrentTypes.HasType(card, CardType.Sorcery),
            _ => false,
        };
}

/// <summary>Reads cast conditions before announcing a spell, without running live trigger callbacks.</summary>
public static class CastPayoffs
{
    public static bool CouldPayOff(Player caster, ICard card, bool allowUnknown = false)
    {
        foreach (var permanent in caster.Zones.Battlefield.CardsView.OfType<Permanent>())
        {
            foreach (var ability in permanent.EffectiveAbilities)
            {
                if (ability is not TriggeredAbility trigger || !ReferenceEquals(trigger.Controller, caster)
                    || !trigger.ActiveZones.Contains(Zones.ZoneType.Battlefield)
                    || trigger.Condition.EventType != typeof(SpellCastEvent)) continue;
                if (trigger.ActiveWhen is null && trigger.InterveningIf is null
                    && trigger.Condition is ControllerCastCondition condition)
                {
                    if (trigger.IsActiveFace() && condition.Accepts(card, caster, trigger)) return true;
                }
                else if (allowUnknown) return true;
            }
        }
        return false;
    }
}
