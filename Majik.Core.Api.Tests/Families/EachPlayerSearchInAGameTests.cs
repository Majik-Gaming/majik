using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// "Each player may search their library for …" (CR 101.4, 608.2d, 701.23): each player in turn order chooses whether to
/// search, and what a player who declines has is a library nobody looked through and nobody shuffled (CR 701.24).
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class EachPlayerSearchInAGameTests
{
    private const string Explorer = "Veteran Explorer";

    [Fact]
    public async Task AnExplorerDies_APlayerWhoDeclinesNeitherLooksNorShuffles()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Bob, "Island", ZoneType.Library);
        var shuffled = game.Record<LibraryShuffledEvent>();
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueLibraryPick(_ => null);
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueLibraryPick(options => options[0]);
        game.Script(game.Bob).QueueLibraryPick(_ => null);

        Kill(game, (Permanent)game.Place(game.Alice, Explorer));
        await game.ResolveAsync();

        game.Script(game.Alice).LibraryPicksSeen.Should().BeEmpty("a player who declines sees nothing of the library");
        shuffled.Select(e => e.Player).Should().Equal(game.Bob);
        game.Bob.Zones.Battlefield.GetCards().Select(card => card.Name).Should().Equal("Island");
        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
    }

    private static void Kill(TestGame game, params Permanent[] cards)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. cards.Select(card => new ZoneMove(card, ZoneType.Graveyard))]);
    }
}
