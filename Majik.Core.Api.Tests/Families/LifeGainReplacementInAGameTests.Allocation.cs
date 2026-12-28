using Majik.Core.Effects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeGainReplacementInAGameTests
{
    [Fact]
    public void ForecastWithoutAReplacementAllocatesNothingAndLeavesTheGameAlone()
    {
        using var game = new TestGame(seed: 11);
        var fingerprint = StateFingerprint.Of(game.Players, game.Services.Stack, 0);
        var after = 0;
        var bytes = AllocationMeasurement.MeasureBytes(() =>
        {
            for (var i = 0; i < 100; i++) after = game.Alice.PreviewLifeGain(3);
        });
        bytes.AtMost(0);
        Assert.Equal(3, after);
        Assert.Equal(fingerprint, StateFingerprint.Of(game.Players, game.Services.Stack, 0));
    }

    [Fact]
    public void OneHundredGainsReadTheStandingReplacementsOncePerGain()
    {
        using var game = new TestGame();
        for (var i = 0; i < 10; i++) game.Place(game.Alice, "Boon Reflection");
        var reads = 0;
        game.Services.Replacements.Register(new CantGainLife(_ => { reads++; return false; }));
        var life = game.Alice.LifeTotal;

        for (var i = 0; i < 100; i++) game.Alice.GainLife(1);

        Assert.Equal(100, reads);
        Assert.Equal(life + 102400, game.Alice.LifeTotal);
    }
}
