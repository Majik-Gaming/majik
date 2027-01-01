using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests;

public sealed class LargeBoardWorkTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(200)]
    [InlineData(400)]
    [InlineData(800)]
    [InlineData(1600)]
    public async Task OneUpkeepResolutionWithTwoBots(int copies)
    {
        using var game = new TestGame();
        using var scope = game.Game.EnterScope();
        var source = (Permanent)game.Place(game.Alice, "Troubling Tribbles");
        Assert.Equal(copies, TokenFactory.CreateCopies(source, game.Alice, copies, game.Services.Zones).Count);
        var agents = game.Players.ToDictionary(player => player,
            player => (IPlayerAgent)BotSeat.Create(player, "Large board", 1));
        var driver = game.Game.Drive(agents);
        using var run = driver.Open();
        driver.BeginStep(StepStateType.Upkeep);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice, agents, driver.ContextFor(game.Alice));
        Assert.Equal(copies + 1, game.Services.Stack.Count);

        var resolved = 0;
        var passes = 0;
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(_ => resolved++);
        game.Services.EventBus.Subscribe<PriorityPassedEvent>(_ =>
        {
            // Leave the other firings in the priority windows up to the measurement boundary.
            if (resolved == 1 && ++passes == 2) game.Services.Stack.Clear();
        });
        var work = new EntryWork();
        game.Services.Effects.EntryWork = work;
        long bytes = await AllocationMeasurement.ObserveProcessBytesAsync(() => driver.PriorityRoundAsync());

        output.WriteLine($"{copies}: {bytes} bytes, {work.BoardCaptures} captures, {work.DayNightReads} day/night, "
            + $"{work.SpeedReads} speed, {work.UpFaceReads} up-face");
        Assert.Equal(1, resolved);
        Assert.Equal(2, passes);
        Assert.Equal(0, work.BoardCaptures);
        Assert.Equal(0, work.DayNightReads);
        Assert.Equal(0, work.SpeedReads);
    }
}
