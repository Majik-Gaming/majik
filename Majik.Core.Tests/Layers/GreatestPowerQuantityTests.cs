using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Layers;

public sealed class GreatestPowerQuantityTests
{
    private static readonly Quantity GreatestControlledPower =
        Quantity.GreatestPower(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));

    [Fact]
    public void LiveAndLayerViewsCompareSignedPowerAndReadZeroForAnEmptyGroup()
    {
        using var game = new TestGame(carol: new());
        var greatest = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var lesser = (Permanent)game.Place(game.Alice, "Hill Giant");
        game.Place(game.Bob, "Hill Giant");
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(greatest, -3, 0));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(lesser, -5, 0));
        var layers = LegacyBoard.Capture(game.Game).Compute();

        Assert.Equal(-1, LiveDefinition.Evaluate(GreatestControlledPower, new LiveScope(null, game.Alice, game.Services.Effects)));
        Assert.Equal(-1, GreatestControlledPower.Evaluate(new EffectScope(layers, default, game.Alice.Ref), default));
        Assert.Equal(0, LiveDefinition.Evaluate(GreatestControlledPower, new LiveScope(null, game.Carol, game.Services.Effects)));
        Assert.Equal(0, GreatestControlledPower.Evaluate(new EffectScope(layers, default, game.Carol.Ref), default));
    }

    [Fact]
    public void ReadingMorePowersDoesNotAllocatePerCreature()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Grizzly Bears");
        var scope = new LiveScope(null, game.Alice, game.Services.Effects);
        var one = AllocationMeasurement.MinimumBytes(Read);

        for (var i = 1; i < 100; i++)
            game.Place(game.Alice, "Hill Giant");
        var hundred = AllocationMeasurement.MeasureBytes(Read).AtMost(one);

        Assert.Equal(one, hundred);
        Assert.Equal(3, LiveDefinition.Evaluate(GreatestControlledPower, scope));

        void Read()
        {
            for (var i = 0; i < 128; i++)
                LiveDefinition.Evaluate(GreatestControlledPower, scope);
        }
    }
}
