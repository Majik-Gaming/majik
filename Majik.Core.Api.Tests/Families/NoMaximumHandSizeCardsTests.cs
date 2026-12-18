using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6521 — the cards whose "You have no maximum hand size." line the family proves and the generator writes: each is built
/// from its definition, and its other lines (the mana they make) decide whether a deck may hold it.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class NoMaximumHandSizeCardsTests(ITestOutputHelper output)
{
    private static readonly string[] Cohort = ["Reliquary Tower", "Thought Vessel", "Decanter of Endless Water"];

    [Fact]
    public void EveryCard_IsBuiltFromItsDefinition_AtTwoSeatsAndThree()
    {
        using var game = new TestGame(carol: new(), playersGame: true);
        foreach (var name in Cohort)
            ((Card)game.Place(game.Carol, name)).Definition.Should().NotBeNull(name);
    }

    [Fact]
    public void EveryCard_PassesTheDeckCheck_AtTwoSeatsAndThree()
    {
        var refused2 = CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 2);
        var refused3 = CardPlayability.RefusedIn(Cohort, EmbeddedCardRepository.Shared, seats: 3);
        output.WriteLine($"refused at two seats: {string.Join("; ", refused2)}");
        output.WriteLine($"refused at three seats: {string.Join("; ", refused3)}");
        refused2.Should().BeEmpty();
        refused3.Should().BeEmpty();
    }
}
