using Majik.Core.Cards;

namespace Majik.Core.Rules;

/// <summary>
/// #4118 — a spell's mana value on the stack (CR 202.3): its mana cost with
/// each X counted as the value announced for it (CR 202.3e, 107.3a). {X}{X}
/// with X = 1 is 2. The one place this is computed; elsewhere (a card in a
/// hand, a permanent) X is 0 and the mana value is the printed one.
/// </summary>
public static class SpellManaValue
{
    public static int Of(ICard card) => With(card, 0);

    public static int Of(Spells.ISpell spell) => With(BasisOf(spell), spell.ChosenX ?? 0);

    internal static int Of(Stack.CastInProgress cast) => cast.AnnouncedManaValue ?? Of(cast.Card);

    /// <summary>The card's mana value in its current zone, including its own spell's announced X (CR 903.3e).</summary>
    internal static int CurrentOf(Card card, Stack.Stack stack)
    {
        // CR 601.2a, 202.3e. The proposal is a spell while payment is pending, even
        // when the engine defers committing the physical zone move.
        if (stack.FindCast(card) is { } cast) return Of(cast);
        // CR 406.3a, 601.2a: inspecting the hidden card keeps zero mana value.
        // A cast quotation uses the spell face the card would present.
        if (card.IsExiledFaceDown && !card.IsProjectingCastFace) return 0;
        if (card is Permanent { Zone: Zones.ZoneType.Battlefield } permanent)
            return permanent.GetEffectiveManaValue();
        if (card.Zone == Zones.ZoneType.Stack)
        {
            foreach (var entry in stack.ObjectsTopFirst)
                if (entry is Spells.Spell { IsCopy: false } spell && ReferenceEquals(card, spell.Card))
                    return Of(spell);
        }
        return Of(card);
    }

    // CR 707.2, 709.3. A copy keeps the mana-value basis of the face(s) copied,
    // including their X symbols, even if the physical card changes zones.
    internal static ValueObjects.ManaCost BasisOf(Spells.ISpell spell) =>
        (spell as Spells.Spell)?.CopiedManaValueBasis ?? BasisOf(spell.Card);

    /// <summary>The mana value with X taken as <paramref name="x"/>, whatever
    /// the card still carries from an earlier cast.</summary>
    internal static int With(ICard card, int x) => With(BasisOf(card), x);

    private static ValueObjects.ManaCost BasisOf(ICard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        return card switch
        {
            Card permanent when Definitions.SelectedFaces.CopyOn(permanent) is { Faces.IsFlip: true } copy
                => ValueObjects.ManaCost.Parse(copy.Values.ManaCost),
            Card concrete => concrete.ManaCostValue,
            _ => ValueObjects.ManaCost.Parse(card.ManaCost),
        };
    }

    internal static int With(ValueObjects.ManaCost cost, int x) => cost.TotalValue + x * cost.XSymbols;
}
