using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TapGroupProductTests
{
    [Theory]
    [InlineData("self-entry", "When this creature enters", "tap all lands target player controls")]
    [InlineData("self-attack", "Whenever this creature attacks", "tap all artifacts")]
    [InlineData("your-step", "At the beginning of your end step", "tap all creatures your opponents control")]
    [InlineData("becomes-tapped", "Whenever this creature becomes tapped", "tap all creatures your opponents control")]
    public async Task PlaysTheInstructionOnTheExistingEvent(string eventId, string head, string words)
    {
        Assert.True(TriggerProductGame.Allowed(head, words));
        var at = TriggerEventGame.All.Single(game => game.Id == eventId);
        var then = TriggerInstructionGame.All.Single(game => game.Id == TapGroupSpellGame.Partition);
        using var game = new TestGame(carol: new(), dave: new());
        await TriggerProductGame.Play(game, game.Alice, game.Alice, at, head, then, words);
    }
}
