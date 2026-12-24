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

    public SpellCastEvent(ISpell spell) : this(spell, null) { }

    internal SpellCastEvent(ISpell spell, int? announcedManaValue) : base(spell)
    {
        AnnouncedManaValue = announcedManaValue ?? Rules.SpellManaValue.Of(spell);
        FromHand = spell is Spell { WasCastFromHand: true, IsCopy: false };
    }
}
