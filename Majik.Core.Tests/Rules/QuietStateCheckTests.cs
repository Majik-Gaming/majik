using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Rules;

public sealed class QuietStateCheckTests
{
    [Theory]
    [InlineData(0, 1000)]
    // The 100-permanent limit catches rebuilding battlefield views before each priority (CR 704.3).
    [InlineData(100, 5000)]
    public void QuietChecksStayWithinTheAllocationBudget(int permanents, int bytesPerCheck)
    {
        using var game = new TestGame(carol: new(), dave: new());
        game.SetTurn(game.Bob);
        for (var i = 0; i < permanents; i++)
            game.Place(game.Players[i % game.Players.Count], new Creature("Bear", "{1}{G}", 2, 2));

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
