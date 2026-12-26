using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.ValueObjects;
using static Majik.Core.Api.Tests.Families.RepeatedSpellNounDiscountGames;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class RepeatedSpellNounSecondEffects : ISecondEffectGames
{
    private const string Family = "spell-cost-reduction";

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(Family, "source/cost modifier", "Controller", ReadTime.Pay),
            Slinger, "family:spell-cost-reduction(1;Klingon spells and Warrior)", "ability[0]",
            new CostModifierDef(ModifierLifetime.Battlefield, AffectedCaster.Controller, CostCondition.Always,
                CostOperation.Reduce, 1, new CostSpellFilter.Either(
                    new CostSpellFilter.Subtype(CardSubtype.Klingon), new CostSpellFilter.Subtype(CardSubtype.Warrior), true)),
            typeof(RepeatedSpellNounDiscountGames), nameof(RepeatedSpellNounDiscountGames.AStolenSourceAndItsCopyDiscountOnlyTheirOwnControllers), [],
            [Worf, "Irenicus's Vile Duplication", "Keiga, the Tide Star"]),
        new(new(Family, "spell/cost filter/Color", "chosen face", ReadTime.Pay),
            Familiar, "family:spell-cost-reduction(1;black spells and green)", "ability[0].Filter.Right",
            new CostSpellFilter.Color(ManaColor.Green),
            typeof(RepeatedSpellNounDiscountGames), nameof(RepeatedSpellNounDiscountGames.TheColourOfTheChosenFaceDeterminesItsDiscount), [],
            [Omen, "Grizzly Bears"]),
    ];
}
