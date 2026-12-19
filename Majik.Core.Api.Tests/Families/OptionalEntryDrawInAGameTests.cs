using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class OptionalEntryDrawInAGameTests
{
    private const string Packleader = "Garruk's Packleader";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PackleaderAsksAtResolutionAndRespectsTheControllersAnswer(bool fourSeats, bool accept)
    {
        var extra = fourSeats ? new TestSeat() : null;
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: extra, dave: extra, playersGame: true);
        CardPlayability.RefusedIn([Packleader, "Soul of the Harvest", "Wirewood Savage"],
            EmbeddedCardRepository.Shared, game.Players.Count).Should().BeEmpty();
        game.Enter(game.Alice, Packleader);
        game.Enter(game.Bob, "Hill Giant");
        game.Enter(game.Alice, "Grizzly Bears");
        game.Services.Triggers.PendingCount.Should().Be(0, "the source, an opponent's creature, and a smaller creature miss the filter");
        var agent = game.Script(game.Alice);
        game.Enter(game.Alice, "Hill Giant");

        game.Services.Triggers.PendingCount.Should().Be(1, "CR 603.5: the choice has not been made");
        agent.YesNoAsked.Should().BeEmpty();
        game.Alice.Zones.Hand.Count.Should().Be(0);
        agent.QueueYesNo(accept);
        await game.ResolveAsync();

        agent.YesNoAsked.Should().Equal($"{Packleader}: draw a card?");
        game.Alice.Zones.Hand.Count.Should().Be(accept ? 1 : 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADrawProhibitionRemovesTheChoiceButAnEmptyLibraryDoesNot(bool prohibited)
    {
        using var game = new TestGame(alice: new(Deck: prohibited ? ["Forest"] : []));
        game.Place(game.Alice, Packleader);
        var agent = game.Script(game.Alice);
        if (prohibited)
        {
            game.Enter(game.Alice, "Hill Giant");
            agent.QueueYesNo(true);
            await game.ResolveAsync();
            game.Alice.Zones.Hand.Count.Should().Be(1);
            game.Place(game.Bob, "Spirit of the Labyrinth");
        }
        else
        {
            agent.QueueYesNo(false);
        }

        game.Enter(game.Alice, "Hill Giant");
        game.Services.Triggers.PendingCount.Should().Be(1);
        await game.ResolveAsync();

        // CR 121.3, 608.2d: an empty library permits the decision. A prohibition removes the second question.
        agent.YesNoAsked.Should().Equal($"{Packleader}: draw a card?");
        game.Alice.TriedToDrawFromEmptyLibrary.Should().BeFalse();
    }

    [Fact]
    public async Task ACounteredPackleaderTriggerAsksNothing()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        game.Place(game.Alice, Packleader);
        game.Enter(game.Alice, "Hill Giant");
        using var scope = game.Game.EnterScope();
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        var firing = game.Services.Stack.Top.Should().BeOfType<TriggeredAbility>().Subject;
        OracleSpellBinder.CounterSpell(game.Services.Stack, firing).Should().BeTrue();
        await game.ResolveAsync();

        game.Script(game.Alice).YesNoAsked.Should().BeEmpty();
        game.Alice.Zones.Hand.Count.Should().Be(0);
    }

    [Fact]
    public async Task AcceptingTheChoiceWithAnEmptyLibraryCanLoseTheGame()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Packleader);
        game.Enter(game.Alice, "Hill Giant");
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        game.Script(game.Alice).YesNoAsked.Should().Equal($"{Packleader}: draw a card?");
        game.Alice.HasLost.Should().BeTrue("CR 121.4: an attempted draw from an empty library loses at the next state-based action check");
    }

    [Fact]
    public async Task TheBotAcceptsTheOptionalDraw()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]));
        game.SetAgent(game.Alice, new DeterministicBotAgent());
        game.Place(game.Alice, Packleader);
        game.Enter(game.Alice, "Hill Giant");
        await game.ResolveAsync();

        game.Alice.Zones.Hand.Count.Should().Be(1);
    }
}
