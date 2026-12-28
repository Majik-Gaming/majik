using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticGoadInAGameTests
{
    [Fact]
    public void CachedGroupGoadScalesWhenAttackersDouble()
    {
        var hundred = Measure(100).ForGrowthBaseline("Static goad with 100 attackers.");
        var twoHundred = Measure(200).AtMost(hundred * 23 / 10,
            $"Static goad with 200 attackers. 100 attackers allocated {hundred:N0} bytes.");

        output.WriteLine($"Static goad with four seats: 100 attackers {hundred:N0} bytes, 200 attackers {twoHundred:N0} bytes.");
    }

    private static AllocationMeasurement.Samples Measure(int attackerCount)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, attackerCount).Select(_ => Ready(game, game.Bob)).ToArray();
        foreach (var goader in game.Players)
            Source(game, "Creatures are goaded.").ChangeController(goader);

        var weight = 0;
        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            game.Services.Effects.BumpGeneration();
            var request = Request(game);
            weight = request.RequirementsToObey;
            foreach (var attacker in attackers)
                foreach (Player player in game.Players)
                    if (player != game.Bob) weight += request.RequirementsObeyed(attacker, player);
        });
        Assert.True(weight > 0, "The static goad must impose attack requirements.");
        return samples;
    }
}
