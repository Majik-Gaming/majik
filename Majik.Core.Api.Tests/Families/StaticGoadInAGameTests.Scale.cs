using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StaticGoadInAGameTests
{
    [Fact]
    public void CachedGroupGoadScalesWhenAttackersDouble()
    {
        var hundred = Measure(100);
        var twoHundred = Measure(200);

        output.WriteLine($"Static goad with four seats: 100 attackers {hundred:N0} bytes, 200 attackers {twoHundred:N0} bytes.");
        Assert.True(twoHundred <= 2.3 * hundred,
            $"Static goad allocated {hundred:N0} bytes for 100 attackers and {twoHundred:N0} for 200 (limit 2.3x).");
    }

    private static long Measure(int attackerCount)
    {
        using var floor = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var attackers = Enumerable.Range(0, attackerCount).Select(_ => Ready(game, game.Bob)).ToArray();
        foreach (var goader in game.Players)
            Source(game, "Creatures are goaded.").ChangeController(goader);

        var weight = 0;
        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            game.Services.Effects.BumpGeneration();
            var request = Request(game);
            weight = request.RequirementsToObey;
            foreach (var attacker in attackers)
                foreach (Player player in game.Players)
                    if (player != game.Bob) weight += request.RequirementsObeyed(attacker, player);
        });
        Assert.True(weight > 0, "The static goad must impose attack requirements.");
        return bytes;
    }
}
