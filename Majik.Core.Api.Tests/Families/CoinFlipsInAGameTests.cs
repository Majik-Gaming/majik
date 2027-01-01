using Xunit;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

public sealed class CoinFlipsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ManaCrypt_OppositeCallsOnTheSameFlipOnlyDamageTheLoser(int seats)
    {
        using var table = TestGame.AtLeastSeats(seats);
        var heads = await CastAndCall(0);
        var tails = await CastAndCall(1);

        Assert.Equal(3, heads + tails);
        Assert.NotEqual(heads, tails);
    }

    private static async Task<int> CastAndCall(int call)
    {
        using var game = new TestGame(new(Deck: ["Swamp"]), seed: 705);
        var crypt = game.Place(game.Alice, "Mana Crypt", ZoneType.Hand);
        Assert.True(await game.CastAsync(game.Alice, crypt));

        game.Script(game.Alice).QueueMode(call);
        var damage = game.Record<DamageDealtEvent>();
        await game.RunTurnAsync(game.Alice);

        return damage.Sum(hit => hit.Amount);
    }
}
