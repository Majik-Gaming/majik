using Majik.Core.Cards;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class GraveyardArrivalSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("spell-instruction", "operand/graveyard arrival", "zone identity", ReadTime.Resolve),
            "Faith's Reward",
            "family:spell-instruction(return-graveyard-arrivals;return to the battlefield all permanent cards in your graveyard "
            + "that were put there from the battlefield this turn)",
            "spell.Effect.Who.Filter.B",
            CurrentCharacteristics.PermanentCardTypes.ToArray().Select(type => ObjectFilter.Is(type))
                .Aggregate((left, right) => left | right) & new ObjectFilter.GraveyardArrival(ZoneType.Battlefield),
            typeof(BattlefieldGraveyardReturnInAGameTests),
            nameof(BattlefieldGraveyardReturnInAGameTests.ReclaimAndMillInResponseChangeTheReturningGroup),
            [4], ["Grizzly Bears", "Hill Giant", "Reclaim", "Thought Scour"]),
    ];
}
