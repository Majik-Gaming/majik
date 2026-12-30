using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Situations around "it" and "that creature" that a line's own game does not set up (CR 603.4, 608.2b-d).</summary>
[OwnCardRows("Scenes with a changed condition, a lost target or an uncrewed Vehicle, which no line game plays.")]
public sealed class PermanentRiderScenesInAGameTests
{
    [Theory]
    [InlineData(2, false, false)]
    [InlineData(2, true, false)]
    [InlineData(4, true, false)]
    [InlineData(4, true, true)]
    public async Task ThePiratesNeedTheOtherArtifactTwice(int seats, bool artifact, bool leaves)
    {
        using var game = Table(seats);
        var bear = Ready(game, game.Players[^1], "Runeclaw Bear");
        var rock = artifact ? Ready(game, game.Alice, "Ornithopter") : null;
        game.Script(game.Alice).QueueTargets([bear]);
        await game.EnterAsync(game.Alice, "Waylaying Pirates");
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
            game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        Assert.Equal(artifact ? 1 : 0, game.Services.Stack.GetAll().Count());
        if (leaves) ScenarioKit.Leave(game, rock!);
        await game.ResolveAsync();
        var works = artifact && !leaves;
        Assert.Equal((works, works ? 1 : 0), (bear.IsTapped, bear.Counters.Count(CounterType.Stun)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATappedCreatureIsStunnedAndTheCardIsDrawnOnlyWithALegalTarget(bool leaves)
    {
        using var game = Table(4);
        game.SetTurn(game.Alice, turn: 2);
        var bear = Ready(game, game.Players[^1], "Runeclaw Bear");
        bear.Tap();
        game.AddMana(game.Alice, "1U");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Cryogenic Stasis", ZoneType.Hand), bear));
        var hand = game.Alice.Zones.Hand.Count;
        if (leaves) ScenarioKit.Leave(game, bear);
        await game.ResolveAsync();
        Assert.Equal((leaves ? 0 : 1, hand + (leaves ? 0 : 1)),
            (bear.Counters.Count(CounterType.Stun), game.Alice.Zones.Hand.Count));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnUncrewedVehicleIsStunnedAndGrows(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice, turn: 2);
        var theirs = Ready(game, game.Players[^1], "Sky Skiff");
        game.AddMana(game.Alice, "1U");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Stall Out", ZoneType.Hand), theirs));
        await game.ResolveAsync();
        Assert.Equal((true, 3), (theirs.IsTapped, theirs.Counters.Count(CounterType.Stun)));

        var mine = Ready(game, game.Alice, "Sky Skiff");
        var rex = (Card)game.Place(game.Alice, "Agonasaur Rex", ZoneType.Hand);
        game.AddMana(game.Alice, "2G");
        game.Script(game.Alice).QueueTargets([mine]);
        Assert.True(await game.ActivateAsync(game.Alice, rex.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();
        Assert.Equal(2, mine.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(mine.HasEffectiveKeyword("Trample") && mine.HasEffectiveKeyword("Indestructible"));
    }

    [Fact]
    public async Task AnAttackTriggerUntapsTheChosenAttackerAndNoOther()
    {
        using var game = Table(4);
        var ride = Ready(game, game.Alice, "Haunted Hellride");
        var giant = Ready(game, game.Alice, "Hill Giant");
        var bear = Ready(game, game.Alice, "Runeclaw Bear");
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(giant, game.Players[^1]), new(bear, game.Bob)]));
        game.Script(game.Alice).QueueTargets([giant]);
        await game.RunTurnAsync(game.Alice, 2);
        Assert.DoesNotContain(ride, Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates);
        Assert.Equal((false, true, 16), (giant.IsTapped, bear.IsTapped, game.Players[^1].LifeTotal));
    }

    [Fact]
    public async Task TheSecondDrawOfAnOpponentsTurnPutsOneCounterAndTheKeywordEnds()
    {
        using var game = Table(4);
        var bard = Ready(game, game.Alice, "Bard the Bowman");
        game.SetTurn(game.Bob, turn: 3);
        game.Script(game.Alice).QueueTargets([bard]);
        foreach (var counters in new[] { 0, 1, 1 })
        {
            game.AddMana(game.Alice, "U");
            Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Opt", ZoneType.Hand)));
            await game.ResolveAsync();
            Assert.Equal((counters, counters == 1),
                (bard.Counters.Count(CounterType.PlusOnePlusOne), bard.HasEffectiveKeyword("Lifelink")));
        }
        game.Services.Effects.ExpireEndOfTurn();
        Assert.Equal((1, false), (bard.Counters.Count(CounterType.PlusOnePlusOne), bard.HasEffectiveKeyword("Lifelink")));
    }

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 20)]);
        return new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null);
    }

    private static Permanent Ready(TestGame game, Player player, string name)
    {
        var permanent = (Permanent)game.Place(player, name);
        permanent.ClearSummoningSickness();
        return permanent;
    }
}
