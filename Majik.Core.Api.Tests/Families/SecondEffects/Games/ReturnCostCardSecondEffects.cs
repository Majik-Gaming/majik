using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ReturnCostCardSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(ReturnCostCardActivationFamily.FamilyName, "operand/committed sacrifice", "zone identity", ReadTime.Resolve),
            ReturnCostCardInAGameTests.Guardian,
            "family:return-cost-card-activation(next-end-step;{4}%2C Sacrifice another nontoken creature: "
                + "Return that card to the battlefield under its owner's control at the beginning of the next end step.)",
            "ability[0].Effect", new EffectDef.ReturnCostCard(ReturnTime.NextEndStep, ReturnedUnder.Owner),
            typeof(ReturnCostCardInAGameTests), nameof(ReturnCostCardInAGameTests.OnlyAPublicCostMoveCanBeFollowed),
            [4, ZoneType.Exile], ["Grizzly Bears"]),
    ];
}
