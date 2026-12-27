using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class FixedDividedDamageSecondEffects : ISecondEffectGames
{
    private const string Family = InstructionSpellFamily.FamilyName;

    public IEnumerable<SecondEffectGame> Games =>
    [
        Case("damage prevention", "Volley of Boulders", 6,
            nameof(FixedDividedDamageInAGameTests.VolleyCanBeCastFromHandAndThenWithFlashback),
            "Wall of Stone"),
        Case("copy targets", "Pyrotechnics", 4,
            nameof(FixedDividedDamageInAGameTests.ACopyRetargetsOnlyTheChosenPositionAndForksKeepTheShares),
            "Twincast", "Wall of Stone", "Colossal Dreadmaw"),
        Case("zone identity", "Pyrotechnics", 4,
            nameof(FixedDividedDamageInAGameTests.Pyrotechnics_LosesTheIllegalTargetsShare),
            "Unsummon", "Grizzly Bears"),
    ];

    private static SecondEffectGame Case(string property, string card, int damage, string method, params string[] helpers) =>
        new(new(Family, "target/divided damage", property, ReadTime.Resolve), card,
            $"family:{Family}({FixedDividedDamageSpellGame.Partition};{card} deals {damage} damage divided as you choose among any number of targets)",
            "spell.Effect", new EffectDef.DivideDamage(0, new QuantityDef.Fixed(damage)),
            typeof(FixedDividedDamageInAGameTests), method, [2], helpers);
}
