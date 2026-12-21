namespace Majik.Core.Cards;

/// <summary>
/// One incarnation of a card: the card's <see cref="Card.InstanceId"/> plus its
/// object sequence number at the time of capture. CR 400.7:
/// an object that moves from one zone to another becomes a new object with no
/// memory of, or relationship to, its previous existence, so a different
/// incarnation of the same card is a different object. Reordering a revealed
/// library card also ends its incarnation (CR 701.20d).
/// <para>A value with equality only. Take one with <see cref="Card.Ref"/>;
/// resolve it with <see cref="Majik.Core.Game.Game.TryGet(ObjectRef)"/>, which
/// gives the card while it is still this object and null once that object
/// has ended. Nothing else compares incarnations.</para>
/// <para>A face-down permanent is named by the card it represents: turning it
/// face up changes no zone, so the reference then gives the card (CR 708.8).</para>
/// <para>What it does not name: a spell as a target. A copy of a spell shares
/// the original's card (CR 707.10), so a reference to the card cannot tell the
/// copy from the original; a spell or ability on the stack is named by its
/// stack object (<see cref="Majik.Core.Targeting.HeldTarget.StackObject"/>). Mana provenance
/// can also store a cardless spell copy's stack object ID with a reserved incarnation (CR 106.3).
/// It has no physical card to resolve.</para>
/// </summary>
/// <param name="CardId">The card's <see cref="Card.InstanceId"/>: the same in a
/// simulated game. For a cardless source of mana, the stack spell ID.</param>
/// <param name="Incarnation">The object's sequence number, or the reserved spell copy tag.</param>
public readonly record struct ObjectRef(Guid CardId, int Incarnation)
{
    // Card incarnations are nonnegative. A spell copy is a cardless object (CR 112.1a, 707.10).
    // The tag keeps mana provenance distinct while reusing the recorded source ID and incarnation.
    private const int SpellCopyIncarnation = -1;

    internal static ObjectRef ForSpellCopy(Guid spellId) => new(spellId, SpellCopyIncarnation);
    internal bool IsSpellCopy => Incarnation == SpellCopyIncarnation;
}
