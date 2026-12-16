using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Bot.Search;

/// <summary>Reads cast criteria without executing the trigger condition.</summary>
internal static class CastPayoffs
{
    public static bool CouldPayOff(Player caster, ICard card, bool allowUnknown = false)
    {
        foreach (var permanent in caster.Zones.Battlefield.GetCards().OfType<Permanent>())
        foreach (var ability in permanent.EffectiveAbilities)
        {
            if (ability is not TriggeredAbility trigger || !ReferenceEquals(trigger.Controller, caster)
                || !trigger.ActiveZones.Contains(ZoneType.Battlefield)
                || trigger.Condition.EventType != typeof(SpellCastEvent)) continue;
            if (trigger.ActiveWhen is not null || trigger.InterveningIf is not null)
            {
                if (allowUnknown) return true;
                continue;
            }
            if (!trigger.IsActiveFace()) continue;
            var matches = trigger.KeywordName == "Prowess"
                ? !CurrentTypes.HasType(card, CardType.Creature)
                : (trigger.Condition as EventTriggerCondition<SpellCastEvent>)?.CastFilter?.Matches(card);
            if (matches ?? allowUnknown) return true;
        }
        return false;
    }
}
