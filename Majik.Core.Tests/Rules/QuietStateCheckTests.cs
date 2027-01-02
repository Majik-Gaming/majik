using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Rules;

public sealed class QuietStateCheckTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0, false, false, 1000)]
    // A quiet check at 100 permanents costs what it costs at one: 1,152 bytes, or 1,808 when it is day.
    // One list of the battlefield made anew for each check (CR 704.3) adds more than 800 and goes over.
    [InlineData(100, false, false, 1500)]
    [InlineData(1, true, false, 2300)]
    [InlineData(100, true, false, 2300)]
    [InlineData(1, true, true, 2300)]
    [InlineData(100, true, true, 2300)]
    public async Task QuietChecksStayWithinTheAllocationBudget(int permanents, bool daybound, bool night, int bytesPerCheck)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Bob);
        for (var i = 0; i < permanents; i++)
            game.Place(game.Players[i % game.Players.Count], new Creature("Bear", "{1}{G}", 2, 2));
        if (daybound)
        {
            // CR 702.145b, d, g: every check asks whether this permanent has to turn.
            if (night) game.Game.DayNight.BecomeNight();
            var visitor = await game.EnterAsync(game.Alice, "Graveyard Trespasser");
            await game.ResolveAsync();
            Assert.Equal(night, visitor.MdfcState?.IsBackFace);
        }
        Assert.Equal(daybound && !night, game.Game.DayNight.IsDay);
        Assert.Equal(night, game.Game.DayNight.IsNight);

        const int checks = 1000;
        void RunChecks()
        {
            for (var i = 0; i < checks; i++)
            {
                var check = game.Services.StateBasedActions.CheckStateBasedActionsAsync(game.Players);
                if (!check.IsCompletedSuccessfully || check.Result)
                    throw new InvalidOperationException("Expected a synchronous check with no actions.");
            }
        }

        var samples = AllocationMeasurement.MeasureBytes(RunChecks);
        output.WriteLine($"{samples.ObservedBytes} bytes for {checks} quiet checks");
        samples.AtMost(checks * bytesPerCheck - 1, $"{permanents} permanents across four seats");
    }
}
