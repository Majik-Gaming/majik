using Majik.Core.Game.Offering;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class OptionalCastPriceScaleTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(100, false)]
    [InlineData(1, true)]
    [InlineData(100, true)]
    public void EachBaseWayIsReadOnce(int count, bool buyback)
    {
        using var game = new TestGame();
        for (var i = 0; i < count; i++)
            game.Place(game.Alice, buyback ? "Capsize" : "Opt", ZoneType.Hand);
        var input = CastOptions.Candidates(game.Alice, game.Context()).Where(way => !way.HasOptionalPrice).ToArray();
        var fingerprint = Fingerprint();
        var (reads, ways) = (0, 0);
        var samples = AllocationMeasurement.MeasureBytes(() =>
        {
            reads = 0;
            ways = 0;
            foreach (var option in input)
            {
                reads++;
                foreach (var _ in CastOptions.ExtraVariants(option)) ways++;
            }
        });
        var bytes = buyback ? samples.ObservedBytes : samples.AtMost(0);
        Assert.Equal(fingerprint, Fingerprint());
        Assert.Equal(count, reads);
        Assert.Equal(buyback ? count : 0, ways);
        output.WriteLine($"{reads} base ways read, {ways} additional offers, {bytes} bytes at equal fingerprints. CPU not measured.");

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }
}
