using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ActivatedNextCastCopySecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new(SimpleActivationFamily.FamilyName, "operand/next instant or sorcery cast", "last known information", ReadTime.Resolve),
            ActivatedNextCastCopyInAGameTests.Post,
            "family:simple-activation(copy-next-instant-or-sorcery;Remove three charge counters from this artifact: "
                + "When you next cast an instant or sorcery spell this turn%2C copy it and you may choose new targets for the copy.)",
            "ability[0].Effect", new EffectDef.CopyNextInstantOrSorcery(UsesIt: true, Joined: true),
            typeof(ActivatedNextCastCopyInAGameTests),
            nameof(ActivatedNextCastCopyInAGameTests.PaysThreeImmediatelyAndOnlyCopiesTheNextCastAfterResolution),
            [4], ["Shock", "Counterspell"]),
    ];
}
