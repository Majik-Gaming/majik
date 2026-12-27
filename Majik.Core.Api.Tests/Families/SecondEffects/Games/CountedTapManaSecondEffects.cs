using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CountedTapManaSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("tap-for-mana", "operand/attack history", "departed opponent", ReadTime.Mana),
            BeaconManaInAGameTests.Beacon, "family:tap-for-mana(the number of opponents you attacked this turn;Battlefront)",
            "ability[0].Counted", new CountedTapManaDef(new QuantityDef.OpponentsAttackedThisTurn()),
            typeof(BeaconManaInAGameTests),
            nameof(BeaconManaInAGameTests.RepeatedAttacksIncludeTheDepartedOpponentAndExcludeWalkersAndBattles),
            [], ["Grizzly Bears"]),
    ];
}
