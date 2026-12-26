using Majik.Core.CardText.Families;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class DistinctNameCountSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("Name", 2),
        Game("copy", 4),
    ];

    private static SecondEffectGame Game(string property, int seats) =>
        new(new(CountedSizeFamily.FamilyName, "operand/count", property, ReadTime.Layers),
            "Awakened Amalgam", "family:counted-size(each the number of differently named lands you control)",
            "ability[0].Power", CountNoun.Read("differently named lands you control", plural: true)!,
            typeof(DistinctNameCountInAGameTests), nameof(DistinctNameCountInAGameTests.TheSizeFollowsTheCurrentNames),
            ["Awakened Amalgam", seats, 0], ["Island", "Forest", "Plains"]);
}
