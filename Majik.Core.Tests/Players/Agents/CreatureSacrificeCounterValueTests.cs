using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Players.Agents;

/// <summary>#4145: what "Sacrifice a creature: put +1/+1 counters" gains is read from the ability's definition:
/// two points a counter for each permanent that gets one and is still there.</summary>
public sealed class CreatureSacrificeCounterValueTests
{
    [Theory]
    // On the source: two counters.
    [InlineData("Voracious Null", "Grizzly Bears", 4)]
    // On each Vampire you control: the Aristocrat alone, as the Bears are given up.
    [InlineData("Indulgent Aristocrat", "Grizzly Bears", 2)]
    // A Vampire given up gets none: the Aristocrat alone again.
    [InlineData("Indulgent Aristocrat", "Bloodflow Connoisseur", 2)]
    // On target creature: two counters.
    [InlineData("Deranged Outcast", "Champion of the Parish", 4)]
    public void TheGainIsTheCountersThatLand(string card, string fodder, int gain)
    {
        using var game = new TestGame();
        var given = (Permanent)game.Place(game.Alice, fodder, ZoneType.Battlefield);
        var source = (Permanent)game.Place(game.Alice, card, ZoneType.Battlefield);
        var ability = source.Abilities.OfType<ActivatedAbility>().Single();

        CreatureSacrificeActivationPolicy.Net(ability, game.Alice, game.Players)
            .Should().Be(gain - SacrificeTradePolicy.GiveUpValue(given));
    }
}
