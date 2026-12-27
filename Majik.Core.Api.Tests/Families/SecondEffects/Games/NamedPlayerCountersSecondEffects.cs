using Majik.Core.Definitions;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class NamedPlayerCountersSecondEffects : ISecondEffectGames
{
    private const string CardName = PlanetKillerInAGameTests.Name;
    private const string Citation = "family:triggered(watched-event;Whenever ~ deals combat damage to a player^ "
        + "put a +1/+1 counter on it for each land that player controls.)";
    private static readonly EffectDef.PutCountedCounters Placement = (EffectDef.PutCountedCounters)RequiredCard.Definition(CardName)
        .Faces[0].Abilities.OfType<TriggeredAbilityDef>().Single().Effect;

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(Key("last battlefield before departure"), CardName, Citation, "ability[0].Effect.Count", Placement.Count,
            typeof(NamedPlayerCountersInAGameTests),
            nameof(NamedPlayerCountersInAGameTests.ARedirectedHitCountsTheNewRecipientsBoardEvenAfterTheyLeave),
            [true], ["Forest"]),
        new(Key("trigger copy"), CardName, Citation, "ability[0].Effect.Count", Placement.Count,
            typeof(PlanetKillerInAGameTests), nameof(PlanetKillerInAGameTests.AStackCopySurvivesAControlChangeAndKeepsTheActualRecipient),
            [], ["Forest"]),
        new(new("triggered", "source/named player counter placement", "counter replacement", ReadTime.Resolve),
            CardName, Citation, "ability[0].Effect", Placement,
            typeof(PlanetKillerInAGameTests),
            nameof(PlanetKillerInAGameTests.CastsForEightSurvivesDestructionAndMustAttackOverGroundBlockers),
            [2], ["Vorinclex, Monstrous Raider", "Forest"]),
    ];

    private static ReadKey Key(string property) => new("triggered", "operand/named player's battlefield count", property, ReadTime.Resolve);
}
