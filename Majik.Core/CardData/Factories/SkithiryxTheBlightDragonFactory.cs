using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Skithiryx has flying and infect (CR 702.9, 702.90). Its damage gives players poison counters
/// and puts -1/-1 counters on creatures (CR 120.3b, 120.3d). The two printed activations grant
/// haste until cleanup (CR 302.6, 702.10, 514.2) and create a regeneration shield (CR 701.19a).
/// </summary>
[CardName("Skithiryx, the Blight Dragon")]
public static class SkithiryxTheBlightDragonFactory
{
    public const string CardName = "Skithiryx, the Blight Dragon";
    public const string PrintedManaCost = "{3}{B}{B}";
    public const int Power = 4;
    public const int Toughness = 4;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            supertypes: new[] { CardSupertype.Legendary },
            subtypes: new[]
            {
                CardSubtype.Phyrexian,
                CardSubtype.Skeleton,
                CardSubtype.Dragon,
            });
        card.SetOwner(owner);
        card.SetController(owner);

        card.AddAbility(new KeywordAbility("Flying", card, owner));
        card.AddAbility(new KeywordAbility("Infect", card, owner));

        // Both named instructions apply to the current bearer, including a Cauldron bearer,
        // and cannot follow it through a zone change (CR 201.5, 400.7).
        card.AddAbility(SelfKeywordGrantFamily.Printed(card, owner, "{B}", "Haste", "Skithiryx"));
        card.AddAbility(RegenerateSelfAbility.Printed(card, owner, "{B}{B}", "Skithiryx"));

        return card;
    }
}
