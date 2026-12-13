using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Goblin Anarchomancer reduces each red or green spell its controller casts.
/// A spell of both colors qualifies once (CR 109.5, 601.2f).
/// </summary>
[CardName("Goblin Anarchomancer")]
public static class GoblinAnarchomancerFactory
{
    private static readonly Majik.Core.Definitions.CostModifierDef PrintedReduction =
        Majik.Core.CardText.Families.CostModifierFamily.ReadPrinted(1, "Each spell you cast that's red or green costs {1} less to cast.");

    public const string CardName = "Goblin Anarchomancer";
    public const string PrintedManaCost = "{R}{G}";
    public const int Power = 2;
    public const int Toughness = 2;

    public static Creature Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Creature(
            name: CardName,
            manaCost: PrintedManaCost,
            power: Power,
            toughness: Toughness,
            subtypes: new[] { CardSubtype.Goblin, CardSubtype.Shaman });

        card.SetOwner(owner);
        card.SetController(owner);

        Majik.Core.CardText.Families.CostModifierFamily.Materialize(card, PrintedReduction);

        return card;
    }
}
