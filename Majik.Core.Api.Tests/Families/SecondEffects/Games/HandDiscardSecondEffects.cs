using Majik.Core.Definitions;
using Majik.Core.Tokens;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class HandDiscardSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:zone-ability(hand;{U/R}{U/R};Discard this card)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Case("source/discard", "zone identity", ReadTime.Pay, "Costs[1]", new CostDef.DiscardSelf()),
        Case("token recipient", "Controller", ReadTime.Resolve, "Effect",
            new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Treasure)),
    ];

    private static SecondEffectGame Case(string role, string property, ReadTime time, string slot, object node) =>
        new(new("zone-ability", role, property, time), HandDiscardActivationInAGameTests.Masterpiece, Citation, "ability[0]." + slot, node,
            typeof(HandDiscardActivationInAGameTests), nameof(HandDiscardActivationInAGameTests.ReplacedDiscardPaysOnceAndTheCopyCreatesTreasureForItsController),
            [], [HandDiscardActivationInAGameTests.RestInPeace, HandDiscardActivationInAGameTests.Mako]);
}
