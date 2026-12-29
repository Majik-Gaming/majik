using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class PaidCounterSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("spell-instruction", "payment payer", "Controller", ReadTime.Resolve), "No More Lies",
            "family:spell-instruction(counter;counter target spell unless its controller pays {3}. If that spell is countered this way%2C exile it instead of putting it into its owner's graveyard)",
            "spell.Effect.Who", new Affected.StackTargetController(0), typeof(CounterUnlessPaidInAGameTests),
            nameof(CounterUnlessPaidInAGameTests.ASpellCastFromAnotherSeatsExileOffersPaymentToItsController), [4, false],
            ["Grizzly Bears"]),
        new(new("spell-instruction", "payment price", "ManaCost", ReadTime.Resolve), "Rethink",
            "family:spell-instruction(counter;counter target spell unless its controller pays {X}%2C where X is its mana value)",
            "spell.Effect.Price.Amount", new QuantityDef.TargetSpellManaValue(0), typeof(CounterUnlessPaidInAGameTests),
            nameof(CounterUnlessPaidInAGameTests.RethinkCountsBothXPipsInTheTargetSpellsManaValue), [4],
            ["Walking Ballista"]),
    ];
}
