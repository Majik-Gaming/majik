using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>When a bot gives up a land for good to save the commander tax (CR 903.8).</summary>
public sealed class CommanderToHandBotTests
{
    private const string Beacon = "Command Beacon";

    /// <summary>A commander of four with a tax of two. The land goes when the taxed price is out of reach this turn, also
    /// because the bot cast its other card first: the plain bot does, the shipped one starts with the commander.</summary>
    public static TheoryData<int, bool, int, string?, bool> Positions()
    {
        var rows = new TheoryData<int, bool, int, string?, bool>();
        foreach (var seats in new[] { 2, 4 })
            foreach (var shippedBot in new[] { false, true })
            {
                rows.Add(seats, shippedBot, 7, null, false);
                rows.Add(seats, shippedBot, 5, null, false);
                rows.Add(seats, shippedBot, 4, null, true);
                rows.Add(seats, shippedBot, 3, null, false);
                rows.Add(seats, shippedBot, 7, "Goblin Piker", false);
                rows.Add(seats, shippedBot, 7, "Gray Ogre", !shippedBot);
                rows.Add(seats, shippedBot, 4, "Mountain", false);
            }

        return rows;
    }

    [Theory]
    [MemberData(nameof(Positions))]
    public async Task TheLandGoesOnlyWhenTheTaxIsOutOfReach(
        int seats, bool shippedBot, int otherLands, string? held, bool gone)
    {
        using var game = Table(seats, "Krenko, Mob Boss");
        var you = game.Alice;
        for (var i = 0; i < 3; i++) game.Place(you, "Colossal Dreadmaw", ZoneType.Library);
        for (var i = 0; i < otherLands; i++) game.Place(you, "Mountain");
        var land = game.Place(you, Beacon);
        var commander = Assert.Single(game.CommandersOf(you));
        game.Game.Commanders.NoteCastFromCommandZone(commander, you);
        var other = held is null ? null : game.Place(you, held, ZoneType.Hand);
        Seat(game, shippedBot);

        await game.RunTurnAsync(you);

        Assert.Equal(gone ? ZoneType.Graveyard : ZoneType.Battlefield, land.Zone);
        // The plain bot casts nothing from a command zone. The shipped one pays the tax.
        var cast = gone || shippedBot && otherLands + (held == "Mountain" ? 1 : 0) >= 5;
        Assert.Equal(cast ? ZoneType.Battlefield : ZoneType.Command, commander.Zone);
        Assert.Equal(cast && !gone ? 2 : 1, game.Game.Commanders.CastsFromCommandZone(commander.Ref.CardId, you.Id));
        if (other is not null) Assert.Equal(shippedBot && held == "Gray Ogre" ? ZoneType.Hand : ZoneType.Battlefield, other.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OfTwoPartnersTheBotTakesTheOneItCanCast(bool shippedBot)
    {
        using var game = Table(4, "Kraum, Ludevic's Opus", "Akiri, Line-Slinger");
        var you = game.Alice;
        for (var i = 0; i < 3; i++) game.Place(you, "Colossal Dreadmaw", ZoneType.Library);
        game.Place(you, "Plains");
        game.Place(you, "Mountain");
        var land = game.Place(you, Beacon);
        var commanders = game.CommandersOf(you).ToArray();
        foreach (var commander in commanders) game.Game.Commanders.NoteCastFromCommandZone(commander, you);
        Seat(game, shippedBot);

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(ZoneType.Command, commanders[0].Zone);
        Assert.Equal(ZoneType.Battlefield, commanders[1].Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACommanderThatCanOnlyBeCastFromTheHandIsWorthTheLand(bool shippedBot)
    {
        using var game = Table(2, "Krenko, Mob Boss");
        var you = game.Alice;
        for (var i = 0; i < 3; i++) game.Place(you, "Colossal Dreadmaw", ZoneType.Library);
        for (var i = 0; i < 7; i++) game.Place(you, "Mountain");
        var land = game.Place(you, Beacon);
        game.Place(game.Bob, "Drannith Magistrate");
        Seat(game, shippedBot);

        await game.RunTurnAsync(you);

        Assert.Equal(ZoneType.Graveyard, land.Zone);
        Assert.Equal(ZoneType.Battlefield, Assert.Single(game.CommandersOf(you)).Zone);
    }

    [Fact]
    public void TheLandStaysWhenTheCommanderIsNotCastThisTurn()
    {
        using var game = Table(4, "Krenko, Mob Boss");
        var you = game.Alice;
        for (var i = 0; i < 4; i++) game.Place(you, "Mountain");
        var land = game.Place(you, Beacon);
        game.Game.Commanders.NoteCastFromCommandZone(Assert.Single(game.CommandersOf(you)), you);

        Assert.True(Worth(you, StepStateType.PreCombatMain));
        Assert.False(Worth(you, StepStateType.End));
        Assert.All(game.Players.Where(player => player != you), player => Assert.False(Worth(player, StepStateType.End)));
        CastingRestrictions.AddCannotCastAnySpellThisTurn(you);
        Assert.False(Worth(you, StepStateType.PreCombatMain));

        bool Worth(Player active, StepStateType step) => CommanderToHandPolicy.Worth(
            new GameContext(you, game.Players, active, 1, step, game.Services.Stack), land);
    }

    [Fact]
    public void AnXCommanderLeavesTheLand()
    {
        using var game = Table(2, "The Goose Mother");
        var you = game.Alice;
        foreach (var name in new[] { "Forest", "Island" }) game.Place(you, name);
        var land = game.Place(you, Beacon);
        game.Game.Commanders.NoteCastFromCommandZone(Assert.Single(game.CommandersOf(you)), you);

        Assert.False(CommanderToHandPolicy.Worth(
            new GameContext(you, game.Players, you, 1, StepStateType.PreCombatMain, game.Services.Stack), land));
    }

    private static void Seat(TestGame game, bool shippedBot) =>
        game.SetAgent(game.Alice, shippedBot
            ? BotSeat.Create(game.Alice, BotSeat.ConfigFor("fixture", 1)) : new HeuristicBotAgent());

    private static TestGame Table(int seats, params string[] commanders) => new(
        alice: new(Commanders: commanders),
        bob: new(Commanders: ["Isamaru, Hound of Konda"]),
        carol: seats == 4 ? new(Commanders: ["Thalia, Guardian of Thraben"]) : null,
        dave: seats == 4 ? new(Commanders: ["Ragavan, Nimble Pilferer"]) : null,
        format: GameFormat.Commander);
}
