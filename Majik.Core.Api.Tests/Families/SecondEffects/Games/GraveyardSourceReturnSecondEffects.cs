using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class GraveyardSourceReturnSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("zone-ability", "source/graveyard return", "zone identity", ReadTime.Resolve),
            "Drownyard Temple", "family:zone-ability(graveyard;{3})", "ability[0].Effect.Who",
            new Affected.GraveyardSource(), typeof(GraveyardSourceReturnInAGameTests),
            nameof(GraveyardSourceReturnInAGameTests.AGraveyardAbilityCannotReturnALaterObject), [4], ["Cling to Dust"]),
    ];
}
