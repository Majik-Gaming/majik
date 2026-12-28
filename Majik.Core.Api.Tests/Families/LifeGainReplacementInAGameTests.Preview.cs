using Majik.Core.Definitions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LifeGainReplacementInAGameTests
{
    [Fact]
    public void ASpellPreviewSeesTheGainThatTheGameWillCommit()
    {
        using var game = new TestGame();
        var player = game.Alice;
        var source = game.Place(player, "Boon Reflection");
        var effect = new EffectDef.GainLife(QuantityDef.Of(3));
        var probe = new LibraryTakeProbe(player, source, X: 0, Game: null, Targeted: []);
        var life = player.LifeTotal;

        var estimate = effect.LifeChange(probe, player);
        player.GainLife(3);

        Assert.Equal(6, player.LifeTotal - life);
        Assert.Equal(6, estimate);
    }
}
