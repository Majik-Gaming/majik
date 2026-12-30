using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CommanderToHandTriggerProductTests
{
    public static IEnumerable<object[]> CommanderPairs() =>
        from at in TriggerEventGame.All
        from head in at.Heads
        let then = new PutOwnedCommanderInstructionGame()
        from words in then.Words
        where at.Excludes(then, head, words) is null && then.Excludes(at, head, words) is null
        select new object[] { at.Id, head, words };

    [Theory]
    [MemberData(nameof(CommanderPairs))]
    public async Task EventsAndStolenSourcesCanMoveOneOwnedCommander(string eventId, string head, string words)
    {
        var at = TriggerEventGame.All.Single(row => row.Id == eventId);
        var instruction = new PutOwnedCommanderInstructionGame();
        Assert.True(TriggerProductGame.Allowed(head, words), $"No reading for: {head}, {words}.");
        var frame = TriggerProductGame.Frame(head, words);
        Assert.Equal(instruction.Id, TriggerProduct.InstructionOf(frame.Effect)?.Id);
        Assert.NotNull(TriggeredLineFamily.ProofOf(frame));
        for (var half = 0; half < at.Halves; half++)
        {
            using var game = new TestGame(
                alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
                carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));
            // A card in a graveyard has no controller. "You" is its owner (CR 108.4, 109.5).
            var controller = at is SelfCyclesEventGame or OwnerGraveyardDepartureEventGame ? game.Alice : game.Bob;
            await TriggerProductGame.Play(game, game.Alice, controller, at, head, instruction, words, half: half);
        }
    }
}
