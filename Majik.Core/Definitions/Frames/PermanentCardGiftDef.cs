using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Spells;

namespace Majik.Core.Definitions;

/// <summary>CR 702.174a–b, e. The optional promise on a permanent spell and its separate enters trigger.</summary>
internal sealed record PermanentCardGiftDef : FrameDef
{
    internal const string GiftKeyword = "Gift a card";

    internal static TriggeredAbilityDef Delivery { get; } =
        new(new TriggerDef.EntersSelf(), new EffectDef.GivePromisedCardGift()) { If = new ConditionDef.GiftWasPromised() };

    internal override void Materialize(FrameBuildContext context)
    {
        context.AddMarker(new KeywordAbility(GiftKeyword, context.Card, context.Card.Owner));
        Delivery.Materialize(context);
    }

    internal static bool IsOfferedOn(Card card)
    {
        if (card.Definition is not { } definition) return false;
        var faces = definition.Faces;
        if (faces.Count != 1)
            return card.SelectedPrint is { } selected && selected.Faces.Any(OffersGift);
        return OffersGift(faces[0]);
    }

    private static bool OffersGift(FaceDef face)
    {
        for (var i = 0; i < face.Abilities.Count; i++)
            if (face.Abilities[i] is PermanentCardGiftDef) return true;
        return false;
    }

    // CR 400.7d, 707.10. Both a spell and a resolving copy supply their own announced recipient.
    internal static Action<Permanent, ObjectRef>? EntryStamp(ISpell spell)
    {
        if (spell is not Spells.Spell { GiftRecipient: { Id: var recipient }, Card: not IGiftClause }) return null;
        return (entrant, _) => entrant.SetPermanentGiftRecipient(recipient);
    }
}
