using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class MaterialForManaSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("Phyrexian Altar", "Sacrifice a creature: Add one mana of any color.",
            new CostDef.Sacrifice(ObjectFilter.Is(CardType.Creature), 1, "a creature")),
        Game("Springleaf Drum", "{T}%2C Tap an untapped creature you control: Add one mana of any color.",
            new CostDef.TapPermanents(1, "creature")),
    ];

    private static SecondEffectGame Game(string card, string printed, CostDef cost) =>
        new(new(MaterialForManaFamily.FamilyName, "resource/" + cost.GetType().Name, "Controller", ReadTime.Pay),
            card, $"family:{MaterialForManaFamily.FamilyName}({printed})", "ability[0].MaterialCost", cost,
            typeof(MaterialForManaLinesInAGameTests), nameof(MaterialForManaLinesInAGameTests.EachOutputPaysThePrintedCost),
            [card], ["Mountain"]);
}
