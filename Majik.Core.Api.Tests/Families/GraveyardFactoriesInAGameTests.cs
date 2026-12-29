using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class GraveyardFactoriesInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void LavarunnerCanAttackOnArrivalOnlyWithTwoSpellsInItsGraveyard(int seats)
    {
        using var game = NewGame(seats);
        var runner = (Permanent)game.Place(game.Alice, "Ghitu Lavarunner", ZoneType.Hand);
        game.MoveOntoBattlefield(game.Alice, runner);
        game.Place(game.Alice, "Opt", ZoneType.Graveyard);
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.Place(game.Bob, "Opt", ZoneType.Graveyard);
        var sorcery = game.Place(game.Alice, "Divination", ZoneType.Exile);

        Assert.Equal((1, 2), StaticBonusProof.Stats(runner));
        Assert.False(CombatAbilities.HasHaste(runner));
        Assert.False(CanAttack());

        GraveyardCountArrangement.Move(game, game.Alice, sorcery, ZoneType.Graveyard);
        Assert.Equal((2, 2), StaticBonusProof.Stats(runner));
        Assert.True(CombatAbilities.HasHaste(runner));
        Assert.True(CanAttack());

        GraveyardCountArrangement.Move(game, game.Alice, sorcery, ZoneType.Exile);
        Assert.False(CanAttack());
        Assert.Equal((1, 2), StaticBonusProof.Stats(runner));

        bool CanAttack() => CombatDeclarationRules.EligibleAttackers(game.Alice, game.Players, game.Services.Effects).Contains(runner);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task FlayerSurveilsThreeOnlyWhenItDealsCombatDamageToAPlayer(int seats, bool hitsPlayer)
    {
        using var game = NewGame(seats);
        var flayer = (Permanent)game.Place(game.Alice, "Grim Flayer");
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.Place(game.Alice, "Ornithopter", ZoneType.Graveyard);
        game.Place(game.Bob, "Opt", ZoneType.Graveyard);
        Assert.Equal((2, 2), StaticBonusProof.Stats(flayer));
        var fourthType = game.Place(game.Alice, "Opt", ZoneType.Graveyard);
        Assert.Equal((4, 4), StaticBonusProof.Stats(flayer));
        GraveyardCountArrangement.Move(game, game.Alice, fourthType, ZoneType.Exile);
        Assert.Equal((2, 2), StaticBonusProof.Stats(flayer));
        GraveyardCountArrangement.Move(game, game.Alice, fourthType, ZoneType.Graveyard);

        var bears = (Permanent)game.Place(game.Bob, hitsPlayer ? "Grizzly Bears" : "Wall of Stone");
        var other = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        for (var i = 0; i < 5; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var top = game.Alice.Zones.Library.CardsView.Skip(1).Take(3).ToArray();
        game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision(top, []));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(flayer, game.Bob), new(other, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new(bears, flayer)]));
        await game.RunTurnAsync(game.Alice);

        Assert.Equal(hitsPlayer ? 16 : 18, game.Bob.LifeTotal);
        foreach (var card in top)
            Assert.Equal(hitsPlayer ? ZoneType.Graveyard : ZoneType.Library, card.Zone);
    }

    private static TestGame NewGame(int seats) =>
        new(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);
}
