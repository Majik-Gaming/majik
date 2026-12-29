using Majik.Core.Events;
using Majik.Core.Spells;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>
/// Domain event fired when a spell is cast.
/// </summary>
public class SpellCastEvent : SpellCastOrCopiedEvent
{
    internal int AnnouncedManaValue { get; }
    internal bool FromHand { get; }
    internal bool FromExile { get; }

    public SpellCastEvent(ISpell spell) : this(spell, null) { }

    internal SpellCastEvent(ISpell spell, int? announcedManaValue, Zones.ZoneType? from = null) : base(spell)
    {
        FromExile = from == Zones.ZoneType.Exile;
        AnnouncedManaValue = announcedManaValue ?? Rules.SpellManaValue.Of(spell);
        FromHand = spell is Spell { WasCastFromHand: true, IsCopy: false };
    }
}
