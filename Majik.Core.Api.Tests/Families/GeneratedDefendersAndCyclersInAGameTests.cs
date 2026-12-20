using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class GeneratedDefendersAndCyclersInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task TheGeneratedCardsAreAdmittedAndCastInPlayersGames(int seats)
    {
        string[] names = ["Shimmering Barrier", "Slipstream Eel", "Wall of Razors"];
        var repository = EmbeddedCardRepository.Shared;
        Assert.Empty(CardPlayability.RefusedIn(names, repository, seats));

        using var game = new TestGame(carol: seats == 3 ? new TestSeat() : null, playersGame: true);
        foreach (var name in names)
        {
            var card = SpellLines.InHandWithItsMana(game, repository.GetByName(name)!);
            Assert.True(await game.CastAsync(game.Alice, card), name);
            await game.ResolveAsync();
            Assert.Equal(ZoneType.Battlefield, card.Zone);
        }
    }
}
