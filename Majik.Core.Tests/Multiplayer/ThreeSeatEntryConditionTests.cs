using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>
/// #6519 — the lands whose tapped entry reads their controller's opponents, at a table of three (CR 102.2, 800.4a):
/// two opponents are two until one of them leaves, and "your opponents control eight or more lands" adds the second
/// and third seats' lands together. Each case plays the card built by name and is claimed in
/// <c>three-seat-proofs.tsv</c>.
/// </summary>
public class ThreeSeatEntryConditionTests
{
    private const OpponentWordings An = OpponentWordings.AnOpponent;

    private readonly TestGame _game = new(carol: new());

    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;

    [Theory]
    [ThreeSeatCase("Bountiful Promenade", 1, An)]
    [ThreeSeatCase("Luxury Suite", 1, An)]
    [ThreeSeatCase("Morphic Pool", 1, An)]
    [ThreeSeatCase("Rejuvenating Springs", 1, An)]
    [ThreeSeatCase("Sea of Clouds", 1, An)]
    [ThreeSeatCase("Spectator Seating", 1, An)]
    [ThreeSeatCase("Spire Garden", 1, An)]
    [ThreeSeatCase("Training Center", 1, An)]
    [ThreeSeatCase("Undergrowth Stadium", 1, An)]
    [ThreeSeatCase("Vault of Champions", 1, An)]
    public void EachOtherSeatIsAnOpponent_UntilOneLeaves(string name)
    {
        // The second and third seats: two opponents for whoever the land enters under.
        ((Permanent)_game.Enter(Carol, name)).IsTapped.Should().BeFalse("Alice and Bob are two opponents");
        ((Permanent)_game.Enter(Alice, name)).IsTapped.Should().BeFalse("Bob and Carol are two opponents");

        _game.Game.Leave(Bob, LeaveReason.Conceded);

        ((Permanent)_game.Enter(Alice, name)).IsTapped.Should().BeTrue("only Carol is left");
    }

    [Theory]
    [ThreeSeatCase("Turbulent Crater", 1, An)]
    [ThreeSeatCase("Turbulent Fen", 1, An)]
    [ThreeSeatCase("Turbulent Moor", 1, An)]
    [ThreeSeatCase("Turbulent Shore", 1, An)]
    [ThreeSeatCase("Turbulent Springs", 1, An)]
    [ThreeSeatCase("Turbulent Steppe", 1, An)]
    [ThreeSeatCase("Turbulent Wetlands", 1, An)]
    [ThreeSeatCase("Turbulent Wilderness", 1, An)]
    public void BothOpponentsLandsAreAddedUp(string name)
    {
        for (var i = 0; i < 8; i++) _game.Place(Alice, "Forest");
        for (var i = 0; i < 4; i++) _game.Place(Bob, "Forest");
        for (var i = 0; i < 3; i++) _game.Place(Carol, "Forest");

        ((Permanent)_game.Enter(Alice, name)).IsTapped.Should().BeTrue("seven between them, and your own are not theirs");

        _game.Place(Carol, "Forest");

        ((Permanent)_game.Enter(Alice, name)).IsTapped.Should().BeFalse("four and four are eight");
    }
}
