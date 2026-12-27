using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class ShuffleRedrawSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:spell-instruction(shuffle-redraw;each player shuffles their hand and graveyard into their library%2C then draws seven cards)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("shuffle batch", "zone replacement"),
        Game("redraw", "draw replacement"),
    ];

    private static SecondEffectGame Game(string role, string property) =>
        new(new("spell-instruction", role, property, ReadTime.Resolve), "Echo of Eons", Citation,
            "spell.Effect", new EffectDef.ShuffleRedraw(new Drawers.Each(DamagedPlayers.Each), ShuffleSources.HandAndGraveyard, 7),
            typeof(ShuffleRedrawInAGameTests), nameof(ShuffleRedrawInAGameTests.EachMoveAndDrawCanBeReplaced),
            [], ["Island"]);
}
