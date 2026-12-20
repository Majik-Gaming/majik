using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Players;

namespace Majik.Core.Abilities;

/// <summary>CR 106.5, 607.2d. The activated half of an entry choice that sets a mana color.</summary>
internal sealed class ChosenColorManaAbility(Permanent land, Player controller, ColorChoice choice,
    bool doubled, SpendRestriction? restriction = null) : ManaAbility(land, controller,
        manaGenerator: ManaRead.FixedChoice(() => choice.LinkedMana(doubled)),
        canActivateCheck: ManaRead.Cost(() => !land.IsTapped), printedManaGenerated: null, spendRestriction: restriction,
        livePreview: () => choice.PreviewLinkedMana(doubled))
{
    internal bool HasLinkedColor => choice.LinkedColor is not null;

    internal void StampCopy(Timestamp copy) => choice.StampCopy(copy);
}
