using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Tests.Multiplayer;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>CR 102.3, 707.5 — "a creature an opponent controls" is offered from every opponent's board and no other.</summary>
public sealed class EntersAsCopyThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Malleable Impostor", 3, OpponentWordings.AnOpponent)]
    public async Task MalleableImpostorIsOfferedTheCreaturesOfBothOpponents()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Grizzly Bears");
        var bobs = game.Place(game.Bob, "Hill Giant");
        var carols = (Permanent)game.Place(game.Carol, "Llanowar Elves");
        var offers = new List<IReadOnlyList<ICard>>();
        game.Script(game.Alice).QueueFromPile(cards =>
        {
            offers.Add(cards);
            return carols;
        });

        var impostor = (Permanent)await game.EnterAsync(game.Alice, "Malleable Impostor");

        var offered = Assert.Single(offers);
        Assert.Equal(2, offered.Count);
        Assert.Contains(bobs, offered);
        Assert.Contains(carols, offered);
        var actual = game.Services.Effects.Compute(impostor);
        Assert.Equal("Llanowar Elves", actual.Name);
        Assert.Contains(CardSubtype.Faerie, actual.Subtypes);
        Assert.True(impostor.HasEffectiveKeyword("Flying"));
    }
}
