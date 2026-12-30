using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Costs;

/// <summary>What the ordered search allocates for each position it visits (CR 601.2g). It names a position by one key,
/// written once: a land that counts permanents lets the plain sources be decided first, and that used to write every
/// key twice.</summary>
public sealed class ManaPaymentPositionKeyTests
{
    [Fact]
    public void ACountedLandBesidePricedSources_WritesOneKeyForEachPosition()
    {
        using var game = new TestGame(orderedManaSearchStateLimit: 200);
        foreach (var name in new[] { "Mana Confluence", "Sunbaked Canyon", "Horizon Canopy", "Aether Hub", "Ramunap Ruins", "Gilded Goose", "Cabal Coffers" })
            ((Permanent)game.Place(game.Alice, name)).ClearSummoningSickness();
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Swamp");
        for (var i = 0; i < 3; i++) TokenFactory.CreateTreasure(game.Alice, game.Services.Zones);
        game.Place(game.Alice, "Sol Ring");
        game.Services.Effects.Register(ControlEffects.Gain((Permanent)game.Place(game.Bob, "Llanowar Elves"), game.Alice));
        game.Alice.GainEnergy(3);
        var spend = ManaSpendContext.ForProspectiveCast(game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand), game.Alice);
        var cost = ManaCost.Parse("{2}{G}{G}");
        long positions = 0;
        void Search()
        {
            ManaPaymentResolver.ResetSearchStates();
            Assert.NotEmpty(new ManaPaymentResolver(game.Services.Effects)
                .OptionsFor(game.Alice, cost, spend, exclude: null, autoAvailable: true).Sources);
            positions = ManaPaymentResolver.OrderedSearchStatesTotal;
        }

        Search();
        Assert.True(positions >= 40, $"the board needs an ordered search, not {positions} positions");

        AllocationMeasurement.MeasureBytes(Search).AtMost(positions * 70_000, $"{positions} positions");
    }
}
