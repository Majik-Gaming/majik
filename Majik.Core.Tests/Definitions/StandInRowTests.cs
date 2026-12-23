using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>A row whose type line names no card type is no printed card (CR 205.2a, 300.1): it must not stop a game from being
/// created. A card with a definition is then built from the definition.</summary>
[Trait("Category", "Guard")]
public sealed class StandInRowTests
{
    [Theory]
    [InlineData("")]
    [InlineData("Card")]
    [InlineData("Legendary")]
    [InlineData("Unknown — Arcane")]
    public void ADefinitionCardOnSuchARowIsBuiltFromItsDefinition(string typeLine)
    {
        using var game = new TestGame();
        var row = new CardEntity { Name = "Lava Spike", TypeLine = typeLine };

        var deck = (Card)DeckCardBuilder.BuildForGame(DeckCardShellBuilder.Build(row), game.Alice, game.Game);
        var direct = (Card)DefinitionBuild.Build(NamedCardFactory.DeclaredDefinitionOf("Lava Spike")!,
            new CardBuildContext(game.Alice, row, game.Services));

        foreach (var card in new[] { deck, direct })
        {
            card.Should().BeOfType<Sorcery>();
            card.PrintedSubtypes.Should().Equal(CardSubtype.Arcane);
            card.ManaCost.Should().Be("{R}");
        }
    }

    [Fact]
    public void EveryRowOfThePoolNamesACardType() =>
        EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(row => row.CanonicalRow is null && !row.HoldsAPrintedCard).Select(row => row.Name).Should().BeEmpty();
}
