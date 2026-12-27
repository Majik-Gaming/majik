using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class AttackLookCastSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;Whenever ~ attacks^ "
        + "look at the top seven cards of your library. You may cast an instant or sorcery spell with mana value less "
        + "than or equal to ~'s power from among them without paying its mana cost. "
        + "Put the rest on the bottom of your library in a random order.)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("Power", ReadTime.Resolve, nameof(AttackLookCastInAGameTests.ItsPowerAtResolutionBoundsACastFromThePrivateSeven),
            [4, 1, true, true], "Guttersnipe"),
        Game("additional price", ReadTime.Pay, nameof(AttackLookCastInAGameTests.ItsCastPaysTheTaxAndARevertedCastIsBottomed),
            [2, true], "Sphere of Resistance", "Lotus Petal"),
        Game("library order", ReadTime.Resolve, nameof(AttackLookCastInAGameTests.ASelectedModeAndItsCopyLookAtDifferentSets),
            [4], "Memnite", "Forest"),
    ];

    private static SecondEffectGame Game(string property, ReadTime time, string method, object[] row, params string[] helpers) =>
        new(new("triggered", "operand/private resolving cast", property, time), AttackLookCastInAGameTests.Dragon,
            Citation, "ability[0].Effect", new EffectDef.LookAndCastBySourcePower(7, new(AttackLookCastInAGameTests.Dragon)),
            typeof(AttackLookCastInAGameTests), method, row, helpers);
}
