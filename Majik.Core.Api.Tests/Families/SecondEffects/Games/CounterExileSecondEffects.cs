using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class CounterExileSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("spell-instruction", "counter destination", "zone replacement", ReadTime.Resolve),
            CounterExileInAGameTests.Dissipate,
            "family:spell-instruction(counter;counter target spell. If that spell is countered this way%2C exile it instead of putting it into its owner's graveyard)",
            "spell.Effect", new EffectDef.CounterSpell(0, ZoneType.Exile), typeof(CounterExileInAGameTests),
            nameof(CounterExileInAGameTests.ExileCanBeRedirectedWithoutUndoingTheCounter), ["Dissipate", "1UU", 4], ["Grizzly Bears"]),
        new(new("modal-spell", "counter destination", "zone replacement", ReadTime.Resolve), "Defabricate",
            "family:modal-spell(one;spell-instruction~Counter target artifact or enchantment spell. If that spell is countered this way%2C exile it instead of putting it into its owner's graveyard"
                + "|spell-instruction~Counter target activated or triggered ability)",
            "spell.Effect.Modes[0].Effect", new EffectDef.CounterSpell(0, ZoneType.Exile), typeof(CounterExileInAGameTests),
            nameof(CounterExileInAGameTests.ExileCanBeRedirectedWithoutUndoingTheCounter), ["Defabricate", "1U", 4], ["Mind Stone"]),
    ];
}
