using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

public sealed class QuietStateCheckTests
{
    [Theory]
    [InlineData(0, false, 1000)]
    // A quiet check at 100 permanents costs what it costs at one: 1,152 bytes, or 1,808 when it is day.
    // One list of the battlefield made anew for each check (CR 704.3) adds more than 800 and goes over.
    [InlineData(100, false, 1500)]
    [InlineData(100, true, 2300)]
    public async Task QuietChecksStayWithinTheAllocationBudget(int permanents, bool day, int bytesPerCheck)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Bob);
        for (var i = 0; i < permanents; i++)
            game.Place(game.Players[i % game.Players.Count], new Creature("Bear", "{1}{G}", 2, 2));
        if (day)
        {
            // CR 702.145d: from now on every check asks whether a permanent has to turn.
            await game.EnterAsync(game.Alice, "Graveyard Trespasser");
            await game.ResolveAsync();
        }
        Assert.Equal(day, game.Game.DayNight.IsDay);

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

        AllocationMeasurement.MeasureBytes(RunChecks)
            .AtMost(checks * bytesPerCheck - 1, $"{permanents} permanents across four seats");
    }
}
