using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A group grant is one resolved effect (CR 611.2c): what it allocates grows with its recipients and nothing
/// else. CPU not measured.</summary>
[Trait("NotAGuard", "Allocation budget of the quoted-abilities release.")]
public sealed class QuotedForATurnAllocationTests(ITestOutputHelper output)
{
    [Fact]
    public void ResolvingAGroupGrantAllocatesByRecipient()
    {
        var none = Measure(recipients: 0).ObservedBytes;
        // Measured on a development PC: 26 KB for one recipient, 8 KB for each of a hundred.
        var one = Measure(recipients: 1).AtMost(none + (64 * 1024));
        var hundred = Measure(recipients: 100).AtMost(none + (100 * 16 * 1024));
        output.WriteLine($"0: {none:N0}; 1: {one:N0}; 100: {hundred:N0} bytes.");
    }

    // A hundred creatures are on the board each time; Alice controls the recipients among them.
    private static AllocationMeasurement.Samples Measure(int recipients)
    {
        TestGame? game = null;
        var samples = AllocationMeasurement.MeasureBytes(
            () => game!.ResolveAsync().GetAwaiter().GetResult(),
            () =>
            {
                game?.Dispose();
                game = new TestGame();
                for (var i = 0; i < 100; i++) game.Place(i < recipients ? game.Alice : game.Bob, "Grizzly Bears");
                var spell = game.Place(game.Alice, "Lightning Volley", ZoneType.Hand);
                game.AddMana(game.Alice, "{3}{R}");
                Assert.True(game.CastAsync(game.Alice, spell).GetAwaiter().GetResult());
            });
        game?.Dispose();
        return samples;
    }
}
