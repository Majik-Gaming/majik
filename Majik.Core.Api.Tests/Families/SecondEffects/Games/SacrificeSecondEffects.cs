using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class SacrificeSecondEffects : ISecondEffectGames
{
    private const string Citation =
        "family:triggered(watched-event;Whenever you sacrifice a Clue^ put a +1/+1 counter on ~.)";
    private const string Game = nameof(SacrificeTriggerRulesTests.SacrificesUseTheLastSubtypeAndControllerEvenWithAnExileReplacement);

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("triggered", SacrificesReads.Subject, "Controller", ReadTime.LookBack),
            "Tireless Tracker", Citation, "ability[0].When", new TriggerDef.Sacrifices(ObjectFilter.Is(CardSubtype.Clue)),
            typeof(SacrificeTriggerRulesTests), Game, [4, true], [ScenarioKit.GraveyardReplacement, "Naturalize", "Dismember"]),
        new(new("triggered", SacrificesReads.Subject + "/HasCardSubtype", "Subtypes", ReadTime.LookBack),
            "Tireless Tracker", Citation, "ability[0].When.What", ObjectFilter.Is(CardSubtype.Clue),
            typeof(SacrificeTriggerRulesTests), Game, [4, true], [ScenarioKit.GraveyardReplacement, "Naturalize", "Dismember"]),
    ];
}
