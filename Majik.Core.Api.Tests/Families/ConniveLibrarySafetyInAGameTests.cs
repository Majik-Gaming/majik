using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Keywords;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 104.3c, 701.50a. Connive draws, so the bot keeps a card for its next draw step, and counts a mill that waits.</summary>
public sealed class ConniveLibrarySafetyInAGameTests
{
    [Theory]
    [InlineData(1, false, false)]
    [InlineData(2, false, true)]
    [InlineData(3, true, false)]
    [InlineData(4, true, true)]
    public async Task TheBotCountsTheCardThatConniveDraws(int library, bool millWaits, bool activates)
    {
        using var game = new TestGame(carol: new(), dave: new());
        for (var i = 0; i < library; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        var source = game.Place(game.Alice, "Hypnotic Grifter");
        if (millWaits)
        {
            game.Script(game.Bob).QueueTargets([game.Alice]);
            await game.EnterAsync(game.Bob, "Desperate Bloodseeker");
            await DefendingPlayerDamageInAGameTests.Announce(game, game.Bob);
            Assert.Single(game.Services.Stack.GetAll());
        }
        var bot = new BotPlayerAgent(game.Alice, new BotConfig("Default", RandomSeed: 5, Strategy: "heuristic"));
        game.SetAgent(game.Alice, bot);
        game.AddMana(game.Alice, "3");

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));

        if (!activates)
        {
            Assert.IsType<PriorityAction.PassAction>(action);
            return;
        }
        Assert.Same(source, Assert.IsType<PriorityAction.ActivateAbility>(action).Ability.Source);
        var actions = game.Record<KeywordActionEvent>();
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.Contains(actions, item => item.Action == KeywordActionFamilies.Connive && item.Player == game.Alice);
        Assert.Equal(1, game.Alice.Zones.Library.Count);
        Assert.False(game.Alice.HasLost);
    }
}
