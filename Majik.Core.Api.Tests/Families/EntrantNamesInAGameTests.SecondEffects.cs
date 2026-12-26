using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The condition with another card's effect in play: an answer in response, a copied enchantment, a second entry.</summary>
public sealed partial class EntrantNamesInAGameTests
{
    // CR 603.4, 608.2h: exiled, the entrant leaves no creature card in the graveyard. Sent there, it does, unless
    // the card's name is another one there or a replacement effect exiles it.
    [Theory]
    [InlineData(2, "Path to Exile", "W", false, 1)]
    [InlineData(4, "Path to Exile", "W", false, 1)]
    [InlineData(2, "Lightning Bolt", "R", false, 0)]
    [InlineData(4, "Lightning Bolt", "R", false, 0)]
    [InlineData(2, "Lightning Bolt", "R", true, 1)]
    [InlineData(4, "Lightning Bolt", "R", true, 1)]
    public async Task AnAnswerInResponseMattersOnlyIfTheCardReachesTheGraveyard(int seats, string answer, string mana,
        bool restInPeace, int drawn)
    {
        using var game = Seats(seats, playersGame: true);
        var project = PutProject(game);
        if (restInPeace) await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var bear = (Permanent)game.Enter(game.Alice, Bear);
        StackTriggers(game);
        Firings(game, project).Should().ContainSingle();

        if (answer == "Path to Exile") game.Script(game.Alice).QueueYesNo(false);
        await ScenarioKit.Cast(game, game.Bob, answer, mana, bear);
        await game.ResolveAsync();

        bear.Zone.Should().Be(drawn == 0 ? ZoneType.Graveyard : ZoneType.Exile);
        Drawn(game.Alice).Should().Be(drawn);
    }

    // CR 400.7, 603.4: the first ability finds the returned creature, a new object with its name; the second one is its own.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABlinkSpellInResponseDrawsForTheReturnedCreatureOnly(int seats)
    {
        using var game = Seats(seats, playersGame: true);
        PutProject(game);
        var bear = (Permanent)game.Enter(game.Alice, Bear);
        StackTriggers(game);

        await ScenarioKit.Cast(game, game.Alice, "Cloudshift", "W", bear);
        await game.ResolveAsync();

        bear.Zone.Should().Be(ZoneType.Battlefield);
        Drawn(game.Alice).Should().Be(1);
        game.Alice.LifeTotal.Should().Be(22);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ASecondEnchantmentThatEnteredAsACopyDrawsToo(int seats)
    {
        using var game = Seats(seats, playersGame: true);
        var project = PutProject(game);
        game.Script(game.Alice).QueueFromPile(project);
        game.Script(game.Alice).QueueYesNo(true);
        var copy = (Permanent)await ScenarioKit.Cast(game, game.Alice, "Copy Enchantment", "UUU");
        await game.ResolveAsync();
        CardNames.Of(copy).Should().Equal(Project);

        await ScenarioKit.Cast(game, game.Alice, Bear, "GG");
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(2);

        game.Leave(copy, ZoneType.Exile);
        await ScenarioKit.Cast(game, game.Alice, "Hill Giant", "RRRR");
        await game.ResolveAsync();
        Drawn(game.Alice).Should().Be(3);
    }

    // CR 603.6a: the enchantment sees what enters with it.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CreaturesThatEnterWithTheEnchantmentAreSeen(int seats)
    {
        using var game = Seats(seats);
        ICard[] together = [game.Place(game.Alice, Bear, ZoneType.Hand), game.Place(game.Alice, Project, ZoneType.Hand),
            game.Place(game.Alice, "Hill Giant", ZoneType.Hand)];

        game.Services.Zones.MoveCardsTo([.. together.Select(card => new ZoneMove(card, ZoneType.Battlefield, game.Alice))]);
        await game.ResolveAsync();

        Drawn(game.Alice).Should().Be(2);
        game.Alice.LifeTotal.Should().Be(22);
    }

    // CR 603.4, 603.10: the board just after the event is the one asked, whatever the order of the moves in it.
    [Theory]
    [InlineData(2, ZoneType.Exile, true, 1)]
    [InlineData(4, ZoneType.Exile, false, 1)]
    [InlineData(2, ZoneType.Graveyard, false, 0)]
    [InlineData(4, ZoneType.Graveyard, true, 0)]
    public async Task ANamesakeThatLeavesInTheSameEventIsAskedWhereItWent(int seats, ZoneType to, bool leavesFirst, int drawn)
    {
        using var game = Seats(seats);
        PutProject(game);
        var namesake = game.Place(game.Alice, Bear);
        var entrant = game.Place(game.Alice, Bear, ZoneType.Hand);
        ZoneMove leaves = new(namesake, to, game.Alice), enters = new(entrant, ZoneType.Battlefield, game.Alice);

        game.Services.Zones.MoveCardsTo(leavesFirst ? [leaves, enters] : [enters, leaves]);
        await game.ResolveAsync();

        Drawn(game.Alice).Should().Be(drawn);
    }

    // CR 201.2a, 708.8: turned face up it is the same object, so it is not "another" creature with its own name.
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AFaceDownEntrantTurnedFaceUpIsNotItsOwnNamesake(int seats, bool another)
    {
        using var game = Seats(seats);
        PutProject(game);
        if (another) game.Place(game.Alice, Bear);
        var card = game.Place(game.Alice, Bear, ZoneType.Hand);
        var entrant = ManifestEffect.ManifestCard(game.Alice, card, game.Services.Zones);
        StackTriggers(game);

        entrant.TurnFaceUp();
        CardNames.Of(entrant).Should().Equal(Bear);
        await game.ResolveAsync();

        Drawn(game.Alice).Should().Be(another ? 0 : 1);
    }

    // CR 716.4: off the stack an adventurer card has only its creature's name, in the graveyard as on the battlefield.
    [Theory]
    [InlineData(2, ZoneType.Graveyard, 0)]
    [InlineData(4, ZoneType.Graveyard, 0)]
    [InlineData(2, ZoneType.Exile, 1)]
    [InlineData(4, ZoneType.Exile, 1)]
    public async Task AnAdventurerCardHasItsCreaturesName(int seats, ZoneType zone, int drawn)
    {
        const string giant = "Bonecrusher Giant";
        using var game = Seats(seats);
        PutProject(game);
        var other = game.Place(game.Alice, giant, zone);
        CardNames.Of(other).Should().Equal(giant);

        game.Enter(game.Alice, giant);
        await game.ResolveAsync();

        Drawn(game.Alice).Should().Be(drawn);
    }

    // CR 109.5, 603.3a: "you" is the ability's controller; the entrant may be another player's by then.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnEntrantStolenInResponseStillHasItsName(int seats)
    {
        using var game = Seats(seats);
        PutProject(game);
        var bear = (Permanent)game.Enter(game.Alice, Bear);
        StackTriggers(game);
        game.Place(game.Bob, Bear);
        game.Services.Effects.Register(ControlEffects.Gain(bear, game.Bob));
        bear.Controller.Should().BeSameAs(game.Bob);

        await game.ResolveAsync();

        Drawn(game.Alice).Should().Be(1);
        Drawn(game.Bob).Should().Be(0);
    }

    // CR 800.4a: the ability leaves the game with its controller, and the others play on.
    [Fact]
    public async Task AControllerWhoLeavesTakesTheFiringAlong()
    {
        using var game = Seats(4);
        var project = PutProject(game);
        var theirs = (Permanent)game.Place(game.Bob, Project);
        game.Enter(game.Alice, Bear);
        game.Enter(game.Bob, Bear);
        StackTriggers(game);
        Firings(game, project).Should().ContainSingle();

        _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        game.CheckStateBasedActions();
        Firings(game, project).Should().BeEmpty();
        Firings(game, theirs).Should().ContainSingle();

        await game.ResolveAsync();
        Drawn(game.Bob).Should().Be(1);
    }
}
