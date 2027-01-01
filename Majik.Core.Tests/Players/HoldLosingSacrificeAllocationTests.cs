using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Players;

public sealed class HoldLosingSacrificeAllocationTests
{
    // The hold is asked of every card a bot could cast: a game with no such card pays nothing for it.
    [Theory]
    [InlineData("Grizzly Bears")]
    [InlineData("Lightning Bolt")]
    [InlineData("Blood Artist")]
    public void TheSacrificeHoldAllocatesNothingForACardWithoutThoseWords(string name)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var card = game.Place(you, name, ZoneType.Hand);
        var context = game.Context(you);
        var hold = new HoldLosingSacrifice();

        AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 1000; i++)
            {
                var question = new CastHoldQuestion(context, you, card, alternative: null);
                if (hold.Holds(ref question)) throw new InvalidOperationException(name);
            }
        }).AtMost(0);
    }
}
