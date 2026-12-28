using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class PairedDrawThreeSeatTests
{
    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [ThreeSeatCase("Commander William Riker", 2, OpponentWordings.TargetOpponent, 2)]
    [ThreeSeatCase("Princess Irulan Corrino", 3, OpponentWordings.TargetOpponent, 2)]
    [ThreeSeatCase("Sky Crier", 2, OpponentWordings.TargetOpponent, 1)]
    public async Task TheThirdSeatCanBeTheOnlyOpponentWhoDraws(string name, int amount)
    {
        using var game = new TestGame(carol: new());
        await Activate(game, name, amount);
    }

    [Fact]
    [ThreeSeatProof("Princess Irulan Corrino", 2, OpponentWordings.AnOpponent)]
    public async Task OnlyTheOpponentWhoDrewTwiceLosesLife()
    {
        using var game = new TestGame(carol: new());
        await Activate(game, "Princess Irulan Corrino", 2);

        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Equal(18, game.Carol.LifeTotal);
    }

    private static async Task Activate(TestGame game, string name, int amount)
    {
        foreach (var player in game.Players)
            for (var i = 0; i < amount; i++) game.Place(player, "Island", ZoneType.Library);
        var creature = (Permanent)game.Place(game.Alice, name);
        creature.ClearSummoningSickness();
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "WWWW");
        var drawn = game.Record<CardDrawnEvent>();

        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(creature.Abilities.OfType<ActivatedAbility>()), game.Carol));
        await game.ResolveAsync();

        var request = Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(2, request.LegalCandidates.Count);
        Assert.Contains(game.Bob, request.LegalCandidates);
        Assert.Contains(game.Carol, request.LegalCandidates);
        Assert.Equal(Enumerable.Repeat(game.Carol, amount).Concat(Enumerable.Repeat(game.Alice, amount)),
            drawn.Select(draw => draw.Player));
    }
}
