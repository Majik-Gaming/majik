using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What happens to the chosen creatures and their players between the choice and the counters (CR 608.2b, 800.4a).</summary>
public sealed class BoundedTargetCountersRulesInAGameTests
{
    private const string Doctor = "Beverly Crusher, Ship's Doctor";

    private static TestGame Seats(int seats)
    {
        TestSeat Seat() => new(Deck: ScenarioKit.Library);
        return new TestGame(Seat(), Seat(), seats > 2 ? Seat() : null, dave: seats > 3 ? Seat() : null);
    }

    private static void Draw(TestGame game, Player player)
    {
        using var scope = game.Game.EnterScope();
        Assert.Single(Fx.DrawCardsForTests(player, 1));
    }

    private static int Plus(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);

    // The second draw puts the ability on the stack aimed at the three; `change` happens before it resolves.
    private static async Task<List<CounterAddedEvent>> SecondDraw(TestGame game, Permanent[] targets, Action change)
    {
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Doctor);
        Draw(game, game.Alice);
        game.Script(game.Alice).QueueTargets([.. targets]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            change();
            return Majik.Core.Players.Agents.PriorityAction.Pass;
        });
        Draw(game, game.Alice);
        var added = game.Record<CounterAddedEvent>();
        await game.ResolveAsync();
        Assert.Equal(0, game.Services.Stack.Count);
        return added;
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ATargetThatCanNoLongerBeChosenGetsNothingAndTheRestTheirs(int seats, bool all)
    {
        using var game = Seats(seats);
        var hexproof = TriggerEventGame.Creature(game, game.Players[^1]);
        var blinked = TriggerEventGame.Creature(game, game.Alice);
        var third = TriggerEventGame.Creature(game, game.Bob);

        var added = await SecondDraw(game, [hexproof, blinked, third], () =>
        {
            game.Services.Effects.Register(AbilityEffects.Grant(hexproof, "Hexproof"));
            game.Services.Zones.MoveCard(blinked, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(blinked, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
            if (all) game.Leave(third, ZoneType.Graveyard);
        });

        Assert.Equal((0, 0, all ? 0 : 1), (Plus(hexproof), Plus(blinked), Plus(third)));
        Assert.Equal(all ? 0 : 1, added.Count);
    }

    [Fact]
    public async Task APhasedOutTargetGetsNothingAndAStolenOneStillGetsItsCounter()
    {
        using var game = Seats(4);
        var phased = TriggerEventGame.Creature(game, game.Bob);
        var stolen = TriggerEventGame.Creature(game, game.Alice);

        var added = await SecondDraw(game, [phased, stolen], () =>
        {
            PhaseGroups.Apply([phased], []);
            game.Services.Effects.Register(ControlEffects.Gain(stolen, game.Carol));
        });

        Assert.Equal((0, 1), (Plus(phased), Plus(stolen)));
        Assert.Single(added);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APlayerWhoLeavesTakesTheirCreatureOrTheirAbility(bool controller)
    {
        using var game = Seats(4);
        var theirs = TriggerEventGame.Creature(game, game.Bob);
        var other = TriggerEventGame.Creature(game, game.Carol);

        var added = await SecondDraw(game, [theirs, other],
            () => game.Game.Leave(controller ? game.Alice : game.Bob, LeaveReason.Conceded));

        Assert.Equal((0, controller ? 0 : 1), (Plus(theirs), Plus(other)));
        Assert.Equal(controller ? 0 : 1, added.Count);
    }

    // CR 616.1, 614.16: each placement is replaced by itself, and only the effect's own controller's creatures gain.
    [Fact]
    public async Task EachPlacementIsReplacedAloneAndSeenOnce()
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Hardened Scales");
        var mine = new[] { TriggerEventGame.Creature(game, game.Alice), TriggerEventGame.Creature(game, game.Alice) };
        var theirs = TriggerEventGame.Creature(game, game.Bob);

        var added = await SecondDraw(game, [.. mine, theirs], static () => { });

        Assert.All(mine, permanent => Assert.Equal(2, Plus(permanent)));
        Assert.Equal(1, Plus(theirs));
        Assert.Equal(3, added.Select(placed => placed.Target).Distinct().Count());
        Assert.Equal(3, added.Count);
    }

    [Theory]
    [InlineData("none", 1)]
    [InlineData("one gone", 1)]
    [InlineData("all gone", 0)]
    public async Task TheSecondSentenceDrawsUnlessEveryChosenCreatureIsGone(string change, int drawn)
    {
        using var game = Seats(2);
        var own = TriggerEventGame.Creature(game, game.Alice);
        var other = TriggerEventGame.Creature(game, game.Bob);
        var spell = game.Place(game.Alice, "Shoulder to Shoulder", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2W");
        game.Script(game.Alice).QueueTargets(change == "none" ? [] : [own, other]);
        Assert.True(await game.CastAsync(game.Alice, spell));
        if (change != "none") game.Leave(other, ZoneType.Graveyard);
        if (change == "all gone") game.Leave(own, ZoneType.Graveyard);

        var hand = game.Alice.Zones.Hand.Count;
        await game.ResolveAsync();

        Assert.Equal(hand + drawn, game.Alice.Zones.Hand.Count);
        Assert.Equal(change == "one gone" ? 1 : 0, Plus(own));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }
}
