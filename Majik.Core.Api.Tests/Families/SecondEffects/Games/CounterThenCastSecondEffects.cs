using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CounterThenCastSecondEffects : ISecondEffectGames
{
    private static readonly string Citation = "family:triggered(watched-event;When ~ enters^ "
        + CounterThenCastInstructionGame.WordsWithCondition.Replace(',', '^') + ".)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("committed exile object", ReadTime.Resolve,
            nameof(CounterThenCastInAGameTests.OnlyTheExactExiledCardCanBeOfferedAndCast), ["stale answer"], "Shock"),
        Game("additional price", ReadTime.Pay, nameof(CounterThenCastInAGameTests.TheNewCastStillPaysTheTax),
            [true], "Shock", "Sphere of Resistance", "Lotus Petal"),
    ];

    private static SecondEffectGame Game(string property, ReadTime time, string method, object[] row, params string[] helpers) =>
        new(new("triggered", "counter and resolving cast", property, time), CounterThenCastInAGameTests.Dragon,
            Citation, "ability[0].Effect", new EffectDef.CounterThenCast(new(0, ZoneType.Exile)),
            typeof(CounterThenCastInAGameTests), method, row, helpers);
}
