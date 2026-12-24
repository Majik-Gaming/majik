using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 603.3d — the bot chooses the target of its own entry damage: an opponent's creature or face, never itself
/// or its own permanent. Real games, the bot choosing.</summary>
public sealed class BotAimsDamageTriggersTests
{
    private static TestGame Table(string strategy)
    {
        var game = new TestGame();
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
        return game;
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task AnyTargetIsAnOpponentsCreatureOrFace(string strategy)
    {
        using var game = Table(strategy);
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        var archer = (Permanent)game.Enter(game.Alice, "Skeleton Archer");
        await game.ResolveAsync();

        game.Alice.LifeTotal.Should().Be(20);
        mine.MarkedDamage.Should().Be(0);
        archer.MarkedDamage.Should().Be(0);
        ((20 - game.Bob.LifeTotal) + theirs.MarkedDamage).Should().Be(1);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task ATargetCreatureIsAnOpponents(string strategy)
    {
        using var game = Table(strategy);
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");

        var kavu = (Permanent)game.Enter(game.Alice, "Flametongue Kavu");
        await game.ResolveAsync();

        theirs.Zone.Should().Be(Majik.Core.Zones.ZoneType.Graveyard);
        mine.Zone.Should().Be(Majik.Core.Zones.ZoneType.Battlefield);
        kavu.MarkedDamage.Should().Be(0);
    }

    // CR 603.3d: with no flier anywhere the trigger is removed, so the creature hurts nothing and is not held.
    [Fact]
    public void ACreatureWhoseEntryDamageHasNothingToTargetIsNotHeld()
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, "Deadshot Minotaur", Majik.Core.Zones.ZoneType.Hand);

        Majik.Core.Players.Agents.EntryReturnPolicy.WorthCasting(card, game.Alice, game.Context(game.Alice)).Should().BeTrue();
    }

    // CR 704.5a: "it deals 4 damage to you" is not cast for the bot's last life.
    [Theory]
    [InlineData("heuristic", 4, false)]
    [InlineData("mcts", 4, false)]
    [InlineData("heuristic", 5, true)]
    [InlineData("mcts", 9, true)]
    public async Task ItDoesNotKillItselfWithItsOwnEntryDamage(string strategy, int life, bool casts)
    {
        using var game = new TestGame(new(Deck: ["Island", "Island"], Life: life), new(Deck: ["Island", "Island"]));
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Mountain");
        var card = game.Place(game.Alice, "Lava Hounds", Majik.Core.Zones.ZoneType.Hand);

        await game.RunTurnAsync(game.Alice);

        card.Zone.Should().Be(casts ? Majik.Core.Zones.ZoneType.Battlefield : Majik.Core.Zones.ZoneType.Hand);
        game.Alice.LifeTotal.Should().Be(casts ? life - 4 : life);
    }

    // The opponent has a library: with none, the search has already won by their next draw (CR 704.5b) and casts nothing.
    // CR 601.2: casting stays legal; the bot does not propose a creature whose mandatory entry damage could only hit its own
    // side (#7006's rule for entry returns).
    [Theory]
    [InlineData("heuristic", "Flametongue Kavu", 4, false, false, false)]
    [InlineData("mcts", "Flametongue Kavu", 4, false, false, false)]
    [InlineData("heuristic", "Flametongue Kavu", 4, false, true, false)]
    [InlineData("heuristic", "Flametongue Kavu", 4, true, false, true)]
    [InlineData("mcts", "Flametongue Kavu", 4, true, false, true)]
    [InlineData("mcts", "Flametongue Kavu", 4, true, true, true)]
    [InlineData("heuristic", "Skeleton Archer", 4, false, false, true)]
    [InlineData("mcts", "Skeleton Archer", 4, false, false, true)]
    [InlineData("heuristic", "Whiptail Moloch", 5, false, false, false)]
    [InlineData("mcts", "Whiptail Moloch", 5, false, false, false)]
    [InlineData("heuristic", "Whiptail Moloch", 5, false, true, true)]
    public async Task ItDoesNotCastOneThatCouldOnlyHitItsOwnSide(string strategy, string name, int lands, bool theyHaveACreature,
        bool itHasAnother, bool casts)
    {
        using var game = new TestGame(new(Deck: ["Island", "Island"]), new(Deck: ["Island", "Island"]));
        game.SetAgent(game.Alice, BotSeat.Create(game.Alice, "Burn", 1, strategy));
        var land = name == "Skeleton Archer" ? "Swamp" : "Mountain";
        for (var i = 0; i < lands; i++) game.Place(game.Alice, land);
        if (theyHaveACreature) game.Place(game.Bob, "Hill Giant");
        if (itHasAnother) game.Place(game.Alice, "Grizzly Bears");
        var card = game.Place(game.Alice, name, Majik.Core.Zones.ZoneType.Hand);

        await game.RunTurnAsync(game.Alice);

        card.Zone.Should().Be(casts ? Majik.Core.Zones.ZoneType.Battlefield : Majik.Core.Zones.ZoneType.Hand);
    }
}
