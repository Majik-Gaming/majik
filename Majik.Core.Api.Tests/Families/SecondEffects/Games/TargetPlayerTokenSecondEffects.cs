using Majik.Core.Definitions;
using Majik.Core.Tokens;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class TargetPlayerTokenSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:modal-spell(two;damage-to-any-target~Prismari Command deals 2 damage to any target|"
        + "spell-instruction~Target player draws two cards%2C then discards two cards|"
        + "spell-instruction~Target player creates a Treasure token|destroy-target~Destroy target artifact)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Case("copy targets", ReadTime.Resolve, nameof(TargetPlayerTokensInAGameTests.ACopyCanChangeEachPlayerIndependently),
            [], ["Twincast"]),
        Case("player hexproof", ReadTime.Offer,
            nameof(TargetPlayerTokensInAGameTests.HexproofExcludesAnOpponentFromTheCreatorOfferButAllowsSelf),
            [], ["Leyline of Sanctity"]),
        Case("departed player", ReadTime.Resolve, nameof(TargetPlayerTokensInAGameTests.EachModeRequiresItsOwnStillLegalPlayer),
            [true, true], ["Leyline of Sanctity"]),
    ];

    private static SecondEffectGame Case(string property, ReadTime time, string method, object[] row, string[] helpers) =>
        new(new("modal-spell", "operand/token creator", property, time), TargetPlayerTokensInAGameTests.Prismari,
            Citation, "spell.Effect.Modes[2].Effect",
            new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Treasure) { Creator = new Affected.Target(0) },
            typeof(TargetPlayerTokensInAGameTests), method, row, helpers);
}
