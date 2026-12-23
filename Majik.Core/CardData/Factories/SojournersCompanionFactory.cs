using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Sojourner's Companion: the body and affinity for artifacts (CR 702.41). Artifact landcycling is attached by its
/// line's family.
/// </summary>
[CardName("Sojourner's Companion")]
public static class SojournersCompanionFactory
{
    private static readonly Majik.Core.Definitions.CostModifierDef PrintedReduction =
        Majik.Core.CardText.Families.CostModifierFamily.ReadPrinted(1, "Affinity for artifacts");

    public const string CardName = "Sojourner's Companion";
    public const string PrintedManaCost = "{7}";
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
            subtypes: new[] { CardSubtype.Salamander });
        card.AddCardType(CardType.Artifact);
        card.SetOwner(owner);
        card.SetController(owner);

        Majik.Core.CardText.Families.CostModifierFamily.Materialize(card, PrintedReduction);
        card.AddAbility(new KeywordAbility("Affinity", card, owner));
        return card;
    }
}
