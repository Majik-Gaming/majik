using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class StepPlayerDrawThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Dictate of Kruphix", 2, OpponentWordings.EachPlayer, 1, 0)]
    [ThreeSeatCase("Font of Mythos", 1, OpponentWordings.EachPlayer, 2, 0)]
    [ThreeSeatCase("Kami of the Crescent Moon", 1, OpponentWordings.EachPlayer, 1, 0)]
    [ThreeSeatCase("Nekusar, the Mindrazer", 1, OpponentWordings.EachPlayer, 1, 2)]
    [ThreeSeatCase("Spiteful Visions", 1, OpponentWordings.EachPlayer, 1, 2)]
    public async Task TheThirdSeatsDrawStepDrawsForThatSeat(string name, int cards, int damage)
    {
        using var game = Stocked();
        await DrawStep(game, name, cards, damage);
    }

    [Fact]
    [ThreeSeatProof("Nekusar, the Mindrazer", 2, OpponentWordings.AnOpponent)]
    public async Task OnlyTheOpponentWhoDrewTakesDamage()
    {
        using var game = Stocked();
        await DrawStep(game, "Nekusar, the Mindrazer", 1, 2);
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact]
    [ThreeSeatProof("Forced Fruition", 1, OpponentWordings.AnOpponent)]
    public async Task OnlyTheOpponentWhoCastDraws()
    {
        using var game = Stocked();
        game.Place(game.Alice, "Forced Fruition");
        game.SetTurn(game.Carol);
        var spell = game.Place(game.Carol, "Ornithopter", ZoneType.Hand);
        var drawn = game.Record<CardDrawnEvent>();
        Assert.True(await game.CastAsync(game.Carol, spell));
        await game.ResolveAsync();
        Assert.Equal(Enumerable.Repeat(game.Carol, 7), drawn.Select(draw => draw.Player));
    }

    private static async Task DrawStep(TestGame game, string name, int cards, int damage)
    {
        game.Place(game.Alice, name);
        var drawn = game.Record<CardDrawnEvent>();
        await game.RunTurnAsync(game.Carol);
        Assert.Equal(Enumerable.Repeat(game.Carol, 1 + cards), drawn.Select(draw => draw.Player));
        Assert.Equal(20 - damage, game.Carol.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    private static TestGame Stocked()
    {
        var game = new TestGame(carol: new());
        foreach (var seat in game.Players)
            for (var i = 0; i < 12; i++) game.Place(seat, "Island", ZoneType.Library);
        return game;
    }
}
