using FluentAssertions;
using Majik.Core.Cards.Types;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

public partial class FactorySpellsInAGameTests
{
    [Fact]
    public async Task RepeatedSpellNoun_GaghSlingerQuotesAndChargesOneDiscountForBothSubtypes()
    {
        const string spell = "Worf, Chief Tactical Officer";
        var alice = new Seat
        {
            Hand = [spell], Battlefield = ["Gagh Slinger"], Lands = Lands(CardSubtype.Plains, 3), AutoPay = true,
        };
        var table = await CastAndCheckCost(alice, new Seat(), 0, new Step(true, spell, () => true), "{1}{W}", 2);
        table.Find(table.Alice, spell, ZoneType.Battlefield).Should().NotBeNull();
    }
}
