using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckValidation;

/// <summary>
/// The second half of the cards of <see cref="CharacteristicsInAGameTests"/>, the same proof. It is a class of its
/// own so that a CI guards leg can take it: the games do not get faster side by side in one process (measured on
/// a hosted runner, 290 s on one collection and 305 s on four), and a card is played for every card the pool proves.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CharacteristicsInAGameTestsSecondHalf
{
    [SlicedTheory(CardRows = true)]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(CharacteristicsInAGameTests.TheOtherCards), MemberType = typeof(CharacteristicsInAGameTests))]
    public Task EveryCard_HasItsPrintedCharacteristics_AndCost(string name) =>
        new CharacteristicsInAGameTests().EveryCard_HasItsPrintedCharacteristics_AndCost(name);
}
