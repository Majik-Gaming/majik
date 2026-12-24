using Majik.Core.Spells;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>A copy of a spell was put onto the stack, once for each copy (CR 707.10). It is not cast: it is no
/// <see cref="SpellCastEvent"/> and adds nothing to the turn's spells. A copy that is cast (CR 707.12) is a cast alone.</summary>
public sealed class SpellCopiedEvent(ISpell spell) : SpellCastOrCopiedEvent(spell);
