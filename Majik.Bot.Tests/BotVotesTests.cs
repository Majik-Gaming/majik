using FluentAssertions;
using Majik.Bot;
using Majik.Core.Keywords;
using Majik.Core.Abilities;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests;

/// <summary>CR 701.38a. The client's bot votes with the shared policy, in a real game.</summary>
public sealed class BotVotesTests
{
    [Theory]
    [InlineData(true, "wild")]
    [InlineData(false, "free")]
    public async Task TheBotBacksItsOwnVoteAndOpposesAnOpponents(bool controls, string expected)
    {
        using var game = new TestGame(carol: new());
        var controller = controls ? game.Bob : game.Alice;
        foreach (var player in game.Players.Where(p => p != game.Bob))
            game.Script(player).QueueChoice(_ => ["wild"]);
        game.SetAgent(game.Bob, new BotPlayerAgent(game.Bob, new BotConfig("Burn")));

        using var scope = game.Game.EnterScope();
        var tally = await VoteAction.RunAsync(
            new ResolutionContext(controller, null, game.Context(), []), controller, ["wild", "free"], "Vote for wild or free.");

        tally.Ballots.Single(ballot => ballot.Voter == game.Bob).Choice.Should().Be(expected);
    }
}
