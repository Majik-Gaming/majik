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

    // CR 701.23b, 701.24a: who searches and takes nothing has still searched, so shuffles. The lands every player found
    // enter at one moment (CR 603.2c, 608.2e).
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EveryPlayerWhoSearchesShuffles_AndAllFoundLandsEnterTogether(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var shuffled = game.Record<LibraryShuffledEvent>();
        var together = game.Record<CardsMovedTogetherEvent>();
        var empty = game.Players[^1];
        foreach (var player in game.Players)
        {
            game.Place(player, "Forest", ZoneType.Library);
            game.Place(player, "Plains", ZoneType.Library);
            game.Place(player, "Scrubland", ZoneType.Library);
            game.Script(player).QueueYesNo(true);
            var takes = !ReferenceEquals(player, empty);
            game.Script(player).QueueLibraryPick(options => takes ? options[0] : null);
            game.Script(player).QueueLibraryPick(options => takes ? options[0] : null);
        }

        Kill(game, (Permanent)game.Place(game.Alice, Explorer));
        together.Clear();
        await game.ResolveAsync();

        shuffled.Select(e => e.Player).Should().Equal(game.Players, "in turn order, the empty-handed one too");
        together.Should().ContainSingle().Which.Moves.Moves.Should().HaveCount(2 * (seats - 1));
        foreach (var player in game.Players)
        {
            player.Zones.Battlefield.GetCards().ToList().Should().HaveCount(ReferenceEquals(player, empty) ? 0 : 2)
                .And.NotContain(card => card.Name == "Scrubland", "a nonbasic land is no basic land card");
        }
    }

    private static void Kill(TestGame game, params Permanent[] cards)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. cards.Select(card => new ZoneMove(card, ZoneType.Graveyard))]);
    }
}
