using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class DividedSpellStepsSecondEffects : ISecondEffectGames
{
    private const string Family = OrderedStepsSpellFamily.FamilyName;
    private const string Card = DividedSpellStepsInAGameTests.Opus;
    private const string Citation = "family:ordered-steps-spell(Magma Opus deals 4 damage divided as you choose among any number of targets. Tap two target permanents. Create a 4/4 blue and red Elemental creature token. Draw two cards)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Case("damage prevention", nameof(DividedSpellStepsInAGameTests.PreventionChangesOnlyTheAffectedShare), [], "Wall of Stone", "Island"),
        Case("copy targets", nameof(DividedSpellStepsInAGameTests.ACopyChangesEachGroupSeparatelyAndAForkKeepsTheShares),
            [], "Twincast", "Counterspell", "Wall of Stone", "Colossal Dreadmaw", "Island", "Forest"),
        Case("zone identity", nameof(DividedSpellStepsInAGameTests.OnlySurvivingSharesAndTapTargetsResolveBeforeCreationAndDraw),
            [4], "Unsummon", "Grizzly Bears", "Island"),
    ];

    private static SecondEffectGame Case(string property, string method, object[] arguments, params string[] helpers) =>
        new(new(Family, "target/divided damage", property, ReadTime.Resolve), Card, Citation,
            "spell.Effect.Steps[0]", new EffectDef.DivideDamage(0, new QuantityDef.Fixed(4)),
            typeof(DividedSpellStepsInAGameTests), method, arguments, helpers);
}
