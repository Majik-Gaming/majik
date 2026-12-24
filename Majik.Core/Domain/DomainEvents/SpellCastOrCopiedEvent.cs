using Majik.Core.Events;
using Majik.Core.Spells;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>A spell came to the stack by being cast (CR 601.2i) or as a copy (CR 707.10): what "whenever you cast or
/// copy a spell" watches. A listener for casts alone watches <see cref="SpellCastEvent"/>.</summary>
public abstract class SpellCastOrCopiedEvent : GameEvent
{
    /// <summary>The spell on the stack.</summary>
    public ISpell Spell { get; }

    private protected SpellCastOrCopiedEvent(ISpell spell) => Spell = spell ?? throw new ArgumentNullException(nameof(spell));
}
