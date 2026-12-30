using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class DamageAndUpkeepThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Frilled Deathspitter", 1, OpponentWordings.TargetOpponent, 2)]
    [ThreeSeatCase("Sun-Crowned Hunters", 1, OpponentWordings.TargetOpponent, 3)]
    public async Task TheSourceDealsItsPrintedDamageToTheChosenThirdSeat(string name, int amount)
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Alice, name);
        var dealer = game.Place(game.Bob, "Grizzly Bears");
        var before = game.Players.Select(seat => seat.LifeTotal).ToArray();
        game.Script(game.Alice).QueueTargets([game.Carol]);
        var damage = game.Record<DamageDealtEvent>();

        DamageFunnel.Deal(source, 1, dealer);
        await game.ResolveAsync();

        Assert.Contains(game.Carol, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.DoesNotContain(game.Alice, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.Equal(amount, Assert.Single(damage, hit => hit.SourceCard == source && hit.TargetPlayer == game.Carol).Amount);
        Assert.Equal(new[] { before[0], before[1], before[2] - amount }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact]
    [ThreeSeatProof("Flumph", 2, OpponentWordings.TargetOpponent)]
    public async Task FlumphDrawsForItsControllerAndTheChosenThirdSeat()
    {
        using var game = WithLibraries();
        var source = game.Place(game.Alice, "Flumph");
        game.Script(game.Alice).QueueTargets([game.Carol]);
        var drawn = game.Record<CardDrawnEvent>();

        DamageFunnel.Deal(source, 1, game.Place(game.Bob, "Grizzly Bears"));
        await game.ResolveAsync();

        Assert.Equal(new object[] { game.Bob, game.Carol }, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.Equal(new[] { game.Alice, game.Carol }, drawn.Select(draw => draw.Player));
    }

    [Theory]
    [ThreeSeatCase("Needletooth Raptor", 1, OpponentWordings.AnOpponent, ZoneType.Graveyard)]
    [ThreeSeatCase("Trapjaw Tyrant", 1, OpponentWordings.AnOpponent, ZoneType.Exile)]
    public async Task DamageToTheSourceAllowsChoosingACreatureOfEitherOpponent(string name, ZoneType destination)
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Alice, name);
        var ally = game.Place(game.Alice, "Runeclaw Bear");
        var other = game.Place(game.Bob, "Grizzly Bears");
        var target = game.Place(game.Carol, "Hill Giant");
        game.Script(game.Alice).QueueTargets([target]);

        DamageFunnel.Deal(source, 1, other);
        await game.ResolveAsync();

        var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
        Assert.Contains(target, offered);
        Assert.Contains(other, offered);
        Assert.DoesNotContain(ally, offered);
        Assert.Equal(destination, target.Zone);
        Assert.Equal(ZoneType.Battlefield, other.Zone);
        if (destination == ZoneType.Exile)
        {
            game.Leave(source, ZoneType.Graveyard);
            Assert.Equal(ZoneType.Battlefield, target.Zone);
        }
    }

    [Fact]
    [ThreeSeatProof("Copper Tablet", 1, OpponentWordings.EachPlayer)]
    public async Task EveryUpkeepHitsItsActivePlayerAndLeavesTheOtherSeatsAlone()
    {
        using var game = new TestGame(carol: new());
        var tablet = game.Place(game.Alice, "Copper Tablet");
        var dealt = game.Record<DamageDealtEvent>();
        foreach (var active in game.Players)
        {
            game.SetTurn(active);
            await game.BeginStepAsync(StepStateType.Upkeep);
        }

        Assert.Equal(game.Players.ToArray(), dealt.Where(hit => hit.SourceCard == tablet).Select(hit => hit.TargetPlayer));
        Assert.All(dealt, hit => Assert.Equal(1, hit.Amount));
    }

    [Fact]
    [ThreeSeatProof("Howling Golem", 1, OpponentWordings.EachPlayer)]
    public async Task HowlingGolemDrawsForAllThreePlayers()
    {
        using var game = WithLibraries();
        var golem = (Permanent)game.Place(game.Alice, "Howling Golem");
        var draws = game.Record<CardDrawnEvent>();
        golem.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(golem, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(new[] { game.Alice, game.Alice, game.Bob, game.Carol }, draws.Select(draw => draw.Player));
    }

    [Fact]
    [ThreeSeatProof("Tenured Oilcaster", 2, OpponentWordings.AnOpponent)]
    [ThreeSeatProof("Tenured Oilcaster", 3, OpponentWordings.EachPlayer)]
    public async Task TheThirdSeatsGraveyardCountsAndTheAttackMillsEachPlayer()
    {
        using var game = WithLibraries();
        var oilcaster = (Permanent)game.Place(game.Alice, "Tenured Oilcaster");
        for (var i = 0; i < 7; i++) game.Place(game.Carol, "Forest", ZoneType.Graveyard);
        Assert.Equal(2, oilcaster.GetEffectivePower());
        game.Place(game.Carol, "Island", ZoneType.Graveyard);
        Assert.Equal(5, oilcaster.GetEffectivePower());
        var moved = game.Record<CardMovedEvent>();
        oilcaster.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(oilcaster, game.Bob)]));

        await game.RunTurnAsync(game.Alice);

        var milled = moved.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Graveyard);
        Assert.Equal(game.Players.ToArray(), milled.Select(move => move.Card.Owner));
    }

    private static TestGame WithLibraries()
    {
        var seat = new TestSeat(Deck: ["Island", "Forest", "Swamp", "Mountain"]);
        return new TestGame(seat, seat, seat);
    }
}
