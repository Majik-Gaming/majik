using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Abilities;

/// <summary>CR 106.5, 607.2d. The activated half of an entry choice that sets a mana color.</summary>
internal sealed class ChosenColorManaAbility(Permanent source, Player controller, ColorChoice choice,
    bool doubled, SpendRestriction? restriction = null) : ManaAbility(source, controller,
        manaGenerator: Makes(choice, doubled),
        canActivateCheck: Untapped(source), printedManaGenerated: null, spendRestriction: restriction,
        livePreview: Shows(choice, doubled))
{
    internal bool HasLinkedColor => choice.LinkedColor is not null;

    internal void StampCopy(Timestamp copy) => choice.StampCopy(copy);

    // Static, so that no callback holds the ability itself: each holds only what it reads.
    private static Func<ManaCost> Makes(ColorChoice choice, bool doubled) =>
        ManaRead.FixedChoice(() => choice.LinkedMana(doubled));

    private static Func<bool> Untapped(Permanent source) => ManaRead.Cost(() => !source.IsTapped);

    private static Func<ManaCost> Shows(ColorChoice choice, bool doubled) => () => choice.PreviewLinkedMana(doubled);
}
