using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Services;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Keywords;

/// <summary>A stack keyword that watches its own exact cast (CR 702.40a, 702.144a).</summary>
internal sealed class ThisSpellCast(bool retainCopiableValues = false) : ITriggerCondition
{
    public Type EventType => typeof(SpellCastEvent);

    public bool Matches(GameEvent e, ITriggeredAbility ability) =>
        e is SpellCastEvent cast && Matches(cast, ability, retainCopiableValues);

    internal static bool Matches(SpellCastEvent cast, ITriggeredAbility ability, bool retainCopiableValues)
    {
        if (!ReferenceEquals(cast.Spell.Card, ability.Source)
            || ability is not TriggeredAbility trigger || cast.Spell.Card is not Card card)
            return false;
        if (retainCopiableValues && cast.Spell is Spell spell) SpellCopier.RetainCast(spell);
        trigger.SetTriggeringObject(card);
        trigger.SetTriggeringCastSpell(cast.Spell);
        return true;
    }
}
