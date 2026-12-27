using Majik.Core.Counters;
using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class RevealTopCountersSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;Parley — At the beginning of combat on your turn^ "
        + "each player reveals the top card of their library^ then draws a card. "
        + "For each nonland card revealed this way^ put a +1/+1 counter on ~.)";
    private const string Slot = "ability[0].Effect.Then.Steps[1]";
    private static readonly QuantityDef.RevealedTopCount Count = new(RevealedTopFilter.Nonland);
    private static readonly EffectDef.PutCountedCounters Placement = new(
        new Affected.ThisObject(RevealTopCountersStateTests.Ambassador), CounterType.PlusOnePlusOne, Count);

    public IEnumerable<SecondEffectGame> Games =>
    [
        Reveal("draw replacement"),
        Reveal("departed player"),
        Counters("counter replacement", nameof(RevealTopCountersInAGameTests.FourSeatsDrawInOrderBeforePlacingDoubledCounters),
            ["Doubling Season", "Grizzly Bears", "Air Elemental"]),
        Counters("zone identity", nameof(RevealTopCountersInAGameTests.ABlinkedSourceCannotReceiveTheOldFiringCounters),
            ["Grizzly Bears", "Air Elemental"]),
    ];

    private static SecondEffectGame Reveal(string property) =>
        new(new("triggered", "operand/revealed top count", property, ReadTime.Resolve),
            RevealTopCountersStateTests.Ambassador, Citation, Slot + ".Count", Count,
            typeof(RevealTopCountersStateTests), nameof(RevealTopCountersStateTests.DrawReplacementAndDepartureKeepTheRevealedCount),
            [], ["Stinkweed Imp", "Grizzly Bears", "Air Elemental"]);

    private static SecondEffectGame Counters(string property, string method, string[] helpers) =>
        new(new("triggered", "source/reveal counter placement", property, ReadTime.Resolve),
            RevealTopCountersStateTests.Ambassador, Citation, Slot, Placement,
            typeof(RevealTopCountersInAGameTests), method, [], helpers);
}

