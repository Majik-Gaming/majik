using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cards the same readers finish: Brainsurge, Brainstone, Conch Horn, Riverwise Augur and Neurok Familiar,
/// every printed line in a real game (CR 401.4, 602.2, 603.6a, 701.20a).</summary>
public sealed class OrderedLibraryPicksReleasedInAGameTests
{
    private static TestGame New(int seats) => new(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);

    // The first name ends on top.
    private static Card[] Library(TestGame game, Player player, params string[] names) => names.Reverse().Select(name =>
    {
        var card = game.Place(player, name, ZoneType.Library);
        player.Zones.Library.RemoveCard(card);
        player.Zones.Library.InsertCardAt(0, card);
        return card;
    }).Reverse().ToArray();

    private static string[] Names(IReadOnlyList<ICard> cards) => [.. cards.Select(card => card.Name)];

    private static void Return(TestGame game, params string[] names) =>
        game.Script(game.Alice).QueueChoice(hand =>
            [.. names.Select(name => (object)hand.Cast<ICard>().First(card => card.Name == name))]);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BrainsurgeDrawsFourAndPutsTheChosenTwoBack(int seats)
    {
        using var game = New(seats);
        Library(game, game.Alice, "Forest", "Island", "Grizzly Bears", "Swamp", "Mountain");
        var draws = game.Record<CardDrawnEvent>();
        var surge = game.Place(game.Alice, "Brainsurge", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2U");
        Return(game, "Swamp", "Forest");

        Assert.True(await game.CastAsync(game.Alice, surge));
        await game.ResolveAsync();

        Assert.Equal(4, draws.Count);
        Assert.Equal(["Island", "Grizzly Bears"], Names(game.Alice.Zones.Hand.CardsView));
        Assert.Equal(["Swamp", "Forest", "Mountain"], Names(game.Alice.Zones.Library.CardsView));
        Assert.Equal(ZoneType.Graveyard, surge.Zone);
    }

    // CR 602.2, 701.21a: the artifact is sacrificed as a cost, so a replacement moves it elsewhere and the rest happens.
    [Theory]
    [InlineData(2, "Brainstone", "2", 3, 2)]
    [InlineData(4, "Brainstone", "2", 3, 2)]
    [InlineData(2, "Conch Horn", "1", 2, 1)]
    [InlineData(4, "Conch Horn", "1", 2, 1)]
    public async Task TheSacrificedArtifactDrawsAndPutsCardsBack(int seats, string name, string mana, int draw, int back)
    {
        using var game = New(seats);
        game.Place(game.Bob, "Rest in Peace");
        var source = (Permanent)game.Place(game.Alice, name);
        var cards = Library(game, game.Alice, "Forest", "Island", "Grizzly Bears", "Swamp");
        var draws = game.Record<CardDrawnEvent>();
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, mana);
        Return(game, back == 2 ? ["Island", "Forest"] : ["Island"]);

        Assert.True(await game.ActivateAsync(game.Alice, source.Abilities.OfType<IActivatedAbility>().Single()));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, source.Zone);
        Assert.Equal(draw, draws.Count);
        Assert.Equal(draw - back, game.Alice.Zones.Hand.CardsView.Count);
        Assert.Same(cards[1], game.Alice.Zones.Library.CardsView[0]);
        if (back == 2) Assert.Same(cards[0], game.Alice.Zones.Library.CardsView[1]);
        Assert.Equal(cards.Length - draw + back, game.Alice.Zones.Library.CardsView.Count);
    }

    // CR 603.3a, 608.2h: the trigger resolves for its controller though the Augur has left.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task RiverwiseAugurDrawsThreeAndPutsTwoBackEvenIfItHasLeft(int seats)
    {
        using var game = New(seats);
        Library(game, game.Alice, "Forest", "Island", "Grizzly Bears", "Swamp");
        Return(game, "Grizzly Bears", "Island");

        var augur = game.Enter(game.Alice, "Riverwise Augur");
        game.Leave(augur, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(["Forest"], Names(game.Alice.Zones.Hand.CardsView));
        Assert.Equal(["Grizzly Bears", "Island", "Swamp"], Names(game.Alice.Zones.Library.CardsView));
    }

    [Theory]
    [InlineData(2, "Howling Mine", ZoneType.Hand)]
    [InlineData(4, "Howling Mine", ZoneType.Hand)]
    [InlineData(2, "Grizzly Bears", ZoneType.Graveyard)]
    [InlineData(4, "Grizzly Bears", ZoneType.Graveyard)]
    public async Task NeurokFamiliarKeepsAnArtifactAndPutsAnythingElseIntoTheGraveyard(int seats, string top, ZoneType to)
    {
        using var game = New(seats);
        var cards = Library(game, game.Alice, top, "Island");
        var reveals = game.Record<CardRevealedEvent>();
        var draws = game.Record<CardDrawnEvent>();

        var familiar = (Permanent)game.Enter(game.Alice, "Neurok Familiar");
        await game.ResolveAsync();

        Assert.True(familiar.HasEffectiveKeyword("Flying"));
        var reveal = Assert.Single(reveals);
        Assert.Same(cards[0], reveal.Card);
        Assert.Null(reveal.Viewers);
        Assert.Empty(draws);
        Assert.Equal(to, cards[0].Zone);
        Assert.Equal([cards[1]], game.Alice.Zones.Library.CardsView);
    }

    // CR 614.6, 701.20a: a replacement takes the card elsewhere, and an empty library shows nothing.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task NeurokFamiliarUnderRestInPeaceExilesAndAnEmptyLibraryShowsNothing(int seats)
    {
        using var game = New(seats);
        game.Place(game.Bob, "Rest in Peace");
        var cards = Library(game, game.Alice, "Grizzly Bears");

        game.Enter(game.Alice, "Neurok Familiar");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, cards[0].Zone);

        var reveals = game.Record<CardRevealedEvent>();
        game.Enter(game.Alice, "Neurok Familiar");
        await game.ResolveAsync();
        Assert.Empty(reveals);
        Assert.False(game.Alice.HasLost);
    }
}
