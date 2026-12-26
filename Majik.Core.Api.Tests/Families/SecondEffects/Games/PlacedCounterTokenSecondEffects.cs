using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class PlacedCounterTokenSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;Flurry — Whenever you cast your second spell each turn^ "
        + "put a rally counter on ~. Then create a 1/1 white Monk creature token with prowess for each rally counter on it.)";

    public IEnumerable<SecondEffectGame> Games =>
    [
        Witness("counter replacement", nameof(TokensPerPlacedCounterInAGameTests.ReplacementChangesTheCountBeforeOneTokenBatch),
            [TokensPerPlacedCounterInAGameTests.Heart, 2, "Vorinclex, Monstrous Raider", 1, 1], "Vorinclex, Monstrous Raider"),
        Witness("last known counters", nameof(TokensPerPlacedCounterInAGameTests.ADepartedHeartCountsTheOldObjectEvenIfTheCardReturns),
            [4, true], "Flicker of Fate"),
        Witness("trigger copy", nameof(TokensPerPlacedCounterInAGameTests.ACopyCountsItsOwnPlacementAndCreatesForItsController),
            [TokensPerPlacedCounterInAGameTests.Heart, 4], "Vorinclex, Monstrous Raider"),
    ];

    private static SecondEffectGame Witness(string property, string test, object[] row, string helper) =>
        new(new("triggered", "source/counter count", property, ReadTime.Resolve), TokensPerPlacedCounterInAGameTests.Heart,
            Citation, "ability[0].Effect.Steps[1].Count", new QuantityDef.SourceCounters(CounterType.Rally, "it"),
            typeof(TokensPerPlacedCounterInAGameTests), test, row, [helper]);
}
