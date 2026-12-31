using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Majik.Core.Api.Tests.WholeCards;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the bot does with a card that lends a quoted ability for a turn: it casts it when the ability does
/// something before cleanup takes it (CR 514.2), and keeps it otherwise.</summary>
[OwnCardRows("The bot casts or keeps each card by what the lent ability would do this turn.")]
[Trait("NotAGuard", "Bot games of the quoted-abilities release.")]
public sealed class QuotedForATurnBotGamesTests
{
    [Theory]
    [InlineData("Feign Death", "Swamp", 2)]
    [InlineData("Feign Death", "Swamp", 4)]
    [InlineData("Undying Malice", "Swamp", 2)]
    [InlineData("Supernatural Stamina", "Swamp", 2)]
    public async Task ItAnswersRemovalOfItsCreatureWithTheReturn(string card, string land, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        game.Place(alice, land);
        var held = game.Place(alice, card, ZoneType.Hand);
        game.SetAgent(alice, new HeuristicBotAgent());
        var bolt = game.Place(bob, "Lightning Bolt", ZoneType.Hand);
        game.AddMana(bob, "{R}");

        Assert.True(await game.CastAsync(bob, bolt, bears));
        await game.ResolveAsync();

        Assert.Contains(held, alice.Zones.Graveyard.GetCards());
        Assert.Contains(bears, alice.Zones.Battlefield.GetCards());
    }

    [Theory]
    [InlineData("Feign Death", 2)]
    [InlineData("Undying Malice", 4)]
    [InlineData("Demonic Gifts", 2)]
    public async Task ItKeepsTheReturnWithNothingToAnswer(string card, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        game.Place(alice, "Grizzly Bears");
        game.Place(bob, "Hill Giant");
        game.Place(alice, "Swamp");
        game.Place(alice, "Swamp");
        game.Place(alice, "Swamp", ZoneType.Library);
        var held = game.Place(alice, card, ZoneType.Hand);
        game.SetAgent(alice, new HeuristicBotAgent());

        await game.RunTurnAsync(alice);

        Assert.Contains(held, alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ItDrawsWithACreatureThatConnects(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        var bears = (Permanent)game.Place(alice, "Grizzly Bears");
        bears.ClearSummoningSickness();
        game.Place(alice, "Forest");
        for (var i = 0; i < 3; i++) game.Place(alice, "Forest", ZoneType.Library);
        var held = game.Place(alice, "Warriors' Lesson", ZoneType.Hand);
        game.SetAgent(alice, new HeuristicBotAgent());

        await game.RunTurnAsync(alice);

        Assert.Contains(held, alice.Zones.Graveyard.GetCards());
        // The turn's draw and the Lesson's.
        Assert.Single(alice.Zones.Library.GetCards());
    }

    [Theory]
    [InlineData("Shoving Match", "Island", 2)]
    [InlineData("Shoving Match", "Island", 4)]
    [InlineData("Brawl", "Mountain", 2)]
    public async Task ItHoldsAGroupGrantThatGivesTheOtherSideMore(string card, string land, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        ((Permanent)game.Place(alice, "Grizzly Bears")).ClearSummoningSickness();
        for (var i = 0; i < 3; i++) ((Permanent)game.Place(bob, "Hill Giant")).ClearSummoningSickness();
        for (var i = 0; i < 5; i++) game.Place(alice, land);
        game.Place(alice, land, ZoneType.Library);
        var held = game.Place(alice, card, ZoneType.Hand);
        game.SetAgent(alice, new HeuristicBotAgent());

        await game.RunTurnAsync(alice);

        Assert.Contains(held, alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData("Retraction Helix", 2)]
    [InlineData("Retraction Helix", 4)]
    [InlineData("Banishing Knack", 2)]
    public async Task ItUsesTheTapItLends(string card, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (alice, bob) = (game.Alice, game.Bob);
        ((Permanent)game.Place(alice, "Grizzly Bears")).ClearSummoningSickness();
        var theirs = game.Place(bob, "Colossal Dreadmaw");
        game.Place(alice, "Island");
        game.Place(alice, "Island", ZoneType.Library);
        var held = game.Place(alice, card, ZoneType.Hand);
        game.SetAgent(alice, new HeuristicBotAgent());

        await game.RunTurnAsync(alice);

        Assert.Contains(held, alice.Zones.Graveyard.GetCards());
        Assert.Contains(theirs, bob.Zones.Hand.GetCards());
    }
}
