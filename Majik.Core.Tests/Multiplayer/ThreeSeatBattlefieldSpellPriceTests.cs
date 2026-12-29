using Majik.Core.CardData;
using Majik.Core.Costs;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class ThreeSeatBattlefieldSpellPriceTests
{
    [Theory]
    [ThreeSeatCase("God-Pharaoh's Statue", 1, OpponentWordings.AnOpponent, "{3}")]
    [ThreeSeatCase("Grand Arbiter Augustin IV", 3, OpponentWordings.AnOpponent, "{2}")]
    [ThreeSeatCase("Thalia, the Survivor", 2, OpponentWordings.AnOpponent, "{2}")]
    public async Task BothOpponentsPayTheTaxAndTheControllerDoesNot(string name, string taxed)
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, name);
        foreach (var caster in game.Players)
        {
            game.SetTurn(caster);
            var ring = game.Place(caster, "Sol Ring", ZoneType.Hand);
            var price = caster == game.Alice ? "{1}" : taxed;
            Assert.Equal(price, CostReduction.TotalCost(ring, caster, game.Players).ToBraceString());
            game.AddMana(caster, price);
            Assert.True(await game.CastAsync(caster, ring));
            Assert.True(caster.ManaPool.IsEmpty);
            await game.ResolveAsync();
        }
    }

    [Fact]
    [ThreeSeatProof("God-Pharaoh's Statue", 2, OpponentWordings.EachOpponent)]
    public async Task StatuesEndStepCostsBothOpponentsOneLife()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest"]), carol: new());
        game.Place(game.Alice, "God-Pharaoh's Statue");
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.Equal(19, game.Carol.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Shadow in the Warp", 2, OpponentWordings.AnOpponent)]
    public async Task ShadowDamagesOnlyTheOpponentWhoCastsAndOnlyOnTheirFirstNoncreatureSpell()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Shadow in the Warp");
        game.SetTurn(game.Carol);
        for (var i = 0; i < 2; i++)
        {
            game.AddMana(game.Carol, "{1}");
            Assert.True(await game.CastAsync(game.Carol, game.Place(game.Carol, "Sol Ring", ZoneType.Hand)));
            await game.ResolveAsync();
            Assert.Equal(18, game.Carol.LifeTotal);
            Assert.Equal(20, game.Bob.LifeTotal);
            Assert.Equal(20, game.Alice.LifeTotal);
        }
    }
}
