using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class CapturedDamageAndLifeThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Coalhauler Swine", 1, OpponentWordings.EachPlayer)]
    [ThreeSeatProof("Grollub", 1, OpponentWordings.EachOpponent)]
    public async Task SimultaneousDamageToOneCreatureAffectsThePrintedGroupOnce()
    {
        using var game = new TestGame(carol: new());
        var swine = game.Place(game.Alice, "Coalhauler Swine");
        var grollub = game.Place(game.Alice, "Grollub");
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Carol, "Grizzly Bears");

        using (DamageFunnel.Simultaneously())
        {
            DamageFunnel.Deal(swine, 1, first);
            DamageFunnel.Deal(swine, 2, second);
        }
        await game.ResolveAsync();
        Assert.Equal(new[] { 17, 17, 17 }, game.Players.Select(seat => seat.LifeTotal));

        DamageFunnel.Deal(grollub, 2, first);
        await game.ResolveAsync();
        Assert.Equal(new[] { 17, 19, 19 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Defiant Bloodlord", 2, OpponentWordings.TargetOpponent)]
    [ThreeSeatProof("Mogg Maniac", 1, OpponentWordings.TargetOpponent)]
    public async Task FiringsMayAimAtEitherOpponentAndUseTheirOwnAmounts()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Defiant Bloodlord");
        game.Script(game.Alice).QueueTargets([game.Carol]);
        using (game.Game.EnterScope()) Fx.GainLife(game.Alice, 4);
        await game.ResolveAsync();
        Assert.Equal(new[] { 24, 20, 16 }, game.Players.Select(seat => seat.LifeTotal));

        var maniac = game.Place(game.Alice, "Mogg Maniac");
        var dealer = game.Place(game.Carol, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([game.Bob]);
        DamageFunnel.Deal(maniac, 2, dealer);
        await game.ResolveAsync();
        Assert.Equal(new[] { 24, 18, 16 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Theory]
    [ThreeSeatProof("Wall of Souls", 2, OpponentWordings.TargetOpponent)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CombatDamageToAWallIsDealtToTheChosenOpponent(int chosen)
    {
        using var game = new TestGame(carol: new());
        var wall = (Permanent)game.Place(game.Alice, "Wall of Souls");
        var attacker = (Permanent)game.Place(game.Carol, "Hill Giant");
        attacker.ClearSummoningSickness();
        game.Place(game.Carol, "Mountain", ZoneType.Library);
        game.Script(game.Carol).QueueAttackers(new CombatPlan([new(attacker, game.Alice)]));
        game.Script(game.Alice).QueueBlockers(new BlockPlan([new(wall, attacker)]));
        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.DoesNotContain(game.Alice, request.LegalCandidates);
            Assert.Contains(game.Bob, request.LegalCandidates);
            Assert.Contains(game.Carol, request.LegalCandidates);
            return [game.Players[chosen]];
        });
        await game.RunTurnAsync(game.Carol);
        Assert.Equal(new[] { 20, chosen == 1 ? 17 : 20, chosen == 2 ? 17 : 20 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Angel of Deliverance", 2, OpponentWordings.AnOpponent)]
    public async Task ADeliriumDamageTriggerCanExileEitherOpponentsCreature()
    {
        using var game = new TestGame(carol: new());
        var angel = game.Place(game.Alice, "Angel of Deliverance");
        var own = game.Place(game.Alice, "Grizzly Bears");
        var bobs = game.Place(game.Bob, "Grizzly Bears");
        var carols = game.Place(game.Carol, "Grizzly Bears");
        foreach (var name in new[] { "Forest", "Opt", "Mind Stone", "Glorious Anthem" })
            game.Place(game.Alice, name, ZoneType.Graveyard);

        game.Script(game.Alice).QueueTargetChoice(request =>
        {
            Assert.Contains(bobs, request.LegalCandidates);
            Assert.Contains(carols, request.LegalCandidates);
            Assert.DoesNotContain(own, request.LegalCandidates);
            return [carols];
        });
        DamageFunnel.Deal(game.Bob, 2, angel);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Exile, carols.Zone);
        Assert.Equal(ZoneType.Battlefield, bobs.Zone);
        Assert.Equal(ZoneType.Battlefield, own.Zone);
    }

    [Fact]
    [ThreeSeatProof("Xyris, the Writhing Storm", 2, OpponentWordings.AnOpponent)]
    public async Task EitherOpponentsExtraDrawCreatesOneSnake()
    {
        var seat = new TestSeat(Deck: ["Forest", "Island", "Mountain"]);
        using var game = new TestGame(seat, seat, seat);
        game.Place(game.Alice, "Xyris, the Writhing Storm");
        await game.RunTurnAsync(game.Bob);
        Assert.DoesNotContain(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);

        using (game.Game.EnterScope())
        {
            Assert.Single(Fx.DrawCardsForTests(game.Alice, 1));
            Assert.Single(Fx.DrawCardsForTests(game.Bob, 1));
            Assert.Single(Fx.DrawCardsForTests(game.Carol, 1));
        }
        await game.ResolveAsync();

        Assert.Equal(2, game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => card.IsToken && card.Name == "Snake Token"));
    }
}
