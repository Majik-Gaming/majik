using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class SelfCyclesSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("zone identity", [true], ScenarioKit.GraveyardReplacement),
        Game("Controller", [false], "Ornithopter"),
    ];

    private static SecondEffectGame Game(string property, object[] row, string helper) =>
        new(new("triggered", "source/cycle", property, ReadTime.Event), "Dismantling Wave",
            "family:triggered(watched-event;When you cycle this card^ destroy all artifacts and enchantments.)",
            "ability[0].When", new TriggerDef.SelfCycles(), typeof(SelfCyclingInAGameTests),
            nameof(SelfCyclingInAGameTests.TheSweepUsesTheSameBatchAfterExileOrAGraveyardDeparture), row, [helper]);
}
