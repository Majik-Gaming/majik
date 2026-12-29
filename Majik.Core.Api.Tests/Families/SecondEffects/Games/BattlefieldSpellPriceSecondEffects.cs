using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class BattlefieldSpellPriceSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(BattlefieldSpellPriceFamily.FamilyName, "source/cost modifier", "Controller", ReadTime.Pay),
            "Thalia, the Survivor", "family:battlefield-spell-price(Noncreature spells your opponents cast cost {1} more to cast.)",
            "ability[0]", new CostModifierDef(ModifierLifetime.Battlefield, AffectedCaster.Opponents,
                CostCondition.Always, CostOperation.Increase, 1, new CostSpellFilter.Except(new CostSpellFilter.Type(CardType.Creature))),
            typeof(BattlefieldSpellPricesInAGameTests), nameof(BattlefieldSpellPricesInAGameTests.OpponentTaxFollowsTheCurrentSourceAtFourSeats),
            [Variant.ControlChange], ["Sol Ring"]),
        new(new(BattlefieldSpellPriceFamily.FamilyName, "spell/cost filter/Keyword", "chosen face", ReadTime.Pay),
            "Warden of Evos Isle", "family:battlefield-spell-price(Creature spells with flying you cast cost {1} less to cast.)",
            "ability[0].Filter.Right", new CostSpellFilter.Keyword(new ObjectFilter.WithKeyword("flying")), typeof(BattlefieldSpellPricesInAGameTests),
            nameof(BattlefieldSpellPricesInAGameTests.ASpellKeywordDiscountReadsTheChosenFace), [],
            ["Whirlwing Stormbrood // Dynamic Soar", "Grizzly Bears"]),
    ];
}
