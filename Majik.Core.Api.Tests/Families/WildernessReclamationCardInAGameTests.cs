using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Wilderness Reclamation (CR 513.1a, 603.2, 701.26b): at your end step, and no other, your lands untap, and they
/// still do when the enchantment has left in response (CR 113.7a).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class WildernessReclamationCardInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    public async Task AtYourEndStep_YourLandsUntap_AndNothingElse(int seats, bool leaves)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var you = game.Alice;
        var reclamation = (Permanent)game.Place(you, "Wilderness Reclamation");
        var forest = (Permanent)game.Place(you, "Forest");
        var island = (Permanent)game.Place(you, "Island");
        var bears = (Permanent)game.Place(you, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Mountain");
        game.SetTurn(you);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            foreach (var permanent in new[] { forest, island, bears, theirs }) permanent.Tap();
            return PriorityAction.Pass;
        });
        var stillTapped = false;
        game.Script(you).QueuePriorityAt(StepStateType.End, _ =>
        {
            stillTapped = forest.IsTapped;
            if (leaves) game.Leave(reclamation, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(you);

        Assert.True(stillTapped, "the lands stay tapped until the end step's ability resolves");
        Assert.False(forest.IsTapped);
        Assert.False(island.IsTapped);
        Assert.True(bears.IsTapped);
        Assert.True(theirs.IsTapped);
    }

    [Fact]
    public async Task AtAnOpponentsEndStep_NothingUntaps()
    {
        using var game = Table.New(deck: ScenarioKit.Library);
        var you = game.Alice;
        game.Place(you, "Wilderness Reclamation");
        var forest = (Permanent)game.Place(you, "Forest");
        game.SetTurn(game.Bob);
        game.Script(game.Bob).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            forest.Tap();
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Bob);

        Assert.True(forest.IsTapped);
    }
}
