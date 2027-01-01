using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.WatchedAttackCohortInAGameTests;

namespace Majik.Core.Api.Tests.Families;

// The turn before this one and the group of Keeper of Keys across departures, copies of the game and saves.
public sealed partial class WatchedEventConditionsInAGameTests
{
    private static int Plus(Permanent p) => p.Counters.Count(CounterType.PlusOnePlusOne);

    // CR 800.4i: dying is losing life, and the turn after still finds it. The departed player keeps the seat.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task AnOpponentWhoDiedLastTurnLostLife(int dies)
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Feast on the Fallen");
        var bear = Bear(game, game.Alice);
        game.Script(game.Alice).QueueTargets([bear]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Players[dies].LoseLife(20);
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Bob, 2);
        Assert.True(game.Players[dies].HasLost);
        Assert.Equal(4, game.Game.Players.Count);
        Assert.Equal(0, Plus(bear));
        var next = game.Players[dies == 2 ? 3 : 2];
        await game.RunTurnAsync(next, 3);
        Assert.Equal(1, Plus(bear));
        await game.RunTurnAsync(game.Alice, 4);
        Assert.Equal(1, Plus(bear));
    }

    // CR 500.7, 725.1: a turn that an effect ended is the last turn of the one after it, here an extra turn.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnEndedTurnIsTheLastTurn(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Feast on the Fallen");
        var bear = Bear(game, game.Alice);
        var opponent = game.Players[^1];
        var stop = game.Place(game.Alice, "Time Stop", ZoneType.Hand);
        game.Script(game.Alice).QueueTargets([bear]);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            opponent.LoseLife(1);
            game.AddMana(game.Alice, "{4}{U}{U}");
            return new PriorityAction.CastSpell(stop, []);
        });
        await game.RunTurnAsync(game.Alice, 2);
        Assert.Equal(ZoneType.Exile, stop.Zone);
        await game.RunTurnAsync(game.Alice, 3); // an extra turn has the ended one before it
        Assert.Equal(1, Plus(bear));
        await game.RunTurnAsync(opponent, 4);
        Assert.Equal(1, Plus(bear));
    }

    // CR 400.7, 603.4: "another" leaves out Ephara herself, not the object she was before she left and returned.
    [Theory]
    [InlineData("alone", 0)]
    [InlineData("alone as a creature", 0)]
    [InlineData("together", 1)]
    [InlineData("token", 1)]
    [InlineData("blinked as a creature", 1)]
    [InlineData("land", 0)]
    [InlineData("opponent", 0)]
    [InlineData("lent", 1)]
    [InlineData("taken later", 0)]
    public async Task EpharaCountsWhatEntered(string kind, int draws)
    {
        using var game = Seats(4);
        var you = game.Alice;
        if (kind.EndsWith("creature", StringComparison.Ordinal))
            for (var i = 0; i < 4; i++) game.Place(you, "Ajani's Pridemate");
        if (kind.EndsWith("creature", StringComparison.Ordinal))
            for (var i = 0; i < 7; i++) game.Place(you, "Savannah Lions");
        var ephara = (Permanent)game.Place(you, "Ephara, God of the Polis", ZoneType.Hand);
        if (kind == "token") game.Place(you, "Ophiomancer");
        var other = (Permanent)game.Place(kind is "opponent" or "lent" or "taken later" ? game.Bob : you,
            kind == "land" ? "Forest" : "Grizzly Bears", ZoneType.Hand);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            void In(Permanent card, Player under) => game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, under);
            switch (kind)
            {
                case "together": game.Services.Zones.MoveCard(other, ZoneType.Hand, ZoneType.Battlefield, you); In(ephara, you); break;
                case "land": In(ephara, you); In(other, you); break;
                case "opponent": In(ephara, you); In(other, game.Bob); break;
                case "lent": In(ephara, you); In(other, you); game.Services.Effects.Register(ControlEffects.Gain(other, game.Bob)); break;
                case "taken later": In(ephara, you); In(other, game.Bob); game.Services.Effects.Register(ControlEffects.Gain(other, you)); break;
                case "token": In(ephara, you); break;
                case "blinked as a creature":
                    In(ephara, you);
                    Assert.True(ephara.IsEffectivelyCreature());
                    game.Leave(ephara, ZoneType.Exile);
                    game.Services.Zones.MoveCard(ephara, ZoneType.Exile, ZoneType.Battlefield, you);
                    break;
                default:
                    In(ephara, you);
                    Assert.Equal(kind == "alone as a creature", ephara.IsEffectivelyCreature());
                    break;
            }
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you, 2);
        var hand = you.Zones.Hand.Count;
        await game.RunTurnAsync(game.Bob, 3);
        Assert.Equal(hand + draws, you.Zones.Hand.Count);
    }

    // CR 611.2c, 514.2: the rule asks who controls a creature now; "you" stays the player whose ability it was.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task KeeperFollowsControlAndEndsWithTheTurn(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var keeper = (Permanent)game.Place(you, "Keeper of Keys", ZoneType.Hand);
        await Enter(game, you, keeper);
        var mine = Bear(game, you);
        var theirs = Bear(game, opponent);
        var blocker = Bear(game, opponent);
        var (attackable, seen) = (Bear(game, you), false);
        game.Script(you).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            seen = true;
            Assert.False(BlockLegality.CanBlock(blocker, mine, out var _));
            Assert.True(BlockLegality.CanBlock(attackable, theirs, out var _));
            game.Services.Effects.Register(ControlEffects.Gain(theirs, you));
            game.Services.Effects.Register(ControlEffects.Gain(keeper, opponent));
            Assert.False(BlockLegality.CanBlock(blocker, theirs, out var _));
            Assert.True(BlockLegality.CanBlock(mine, keeper, out var _));
            Assert.False(BlockLegality.CanBlock(blocker, mine, out var _));

            // a copy of the game carries it, with the copy's own "you"
            var (copyGame, copy) = GameBuilder.BuildCopy(game.Game.Players, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            Permanent Of(Permanent p) => (Permanent)copy.CardMap[p.InstanceId];
            Assert.NotSame(mine, Of(mine));
            Assert.False(BlockLegality.CanBlock(Of(blocker), Of(mine), out var _));
            Assert.False(BlockLegality.CanBlock(Of(blocker), Of(theirs), out var _));
            Assert.True(BlockLegality.CanBlock(Of(mine), Of(keeper), out var _));
            copyGame.Services.Effects.Register(ControlEffects.Gain(Of(blocker), copy.PlayerFor(you)));
            Assert.False(BlockLegality.CanBlock(Of(keeper), Of(blocker), out var _));
            Assert.True(BlockLegality.CanBlock(keeper, blocker, out var _));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(you, 2);
        Assert.True(seen);
        Assert.True(BlockLegality.CanBlock(blocker, mine, out _));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfTheGameRemembersTheTurnBefore(int seats)
    {
        using var game = Seats(seats);
        var you = game.Alice;
        var opponent = game.Players[^1];
        var feast = (Permanent)game.Place(you, "Feast on the Fallen");
        var bear = Bear(game, you);
        game.Script(you).QueueTargets([bear]);
        game.Script(you).QueuePriorityAt(StepStateType.End, _ => { opponent.LoseLife(1); return PriorityAction.Pass; });
        await game.RunTurnAsync(you, 2);
        var seen = false;
        game.Script(opponent).QueuePriorityAt(StepStateType.Upkeep, _ =>
        {
            seen = true;
            Assert.True(HasFired(game, feast));
            var (_, copy) = GameBuilder.BuildCopy(game.Game.Players, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            var (_, again) = GameBuilder.BuildCopy(copy.Players, copy.Stack!, copy.TurnState!, game.Services.Cards);
            foreach (var state in new[] { copy, again })
            {
                var self = state.Players[0];
                Assert.NotSame(you, self);
                Assert.True(state.TurnState!.LostLifeLastTurn(self, opponent: true));
                Assert.False(state.TurnState!.LostLifeLastTurn(self, opponent: false));
                var firing = Assert.Single(state.Stack!.GetAll().OfType<TriggeredAbility>());
                Assert.True(firing.InterveningIf!());
            }
            copy.TurnState!.ClosePreviousTurn(copy.Players);
            Assert.False(copy.TurnState!.LostLifeLastTurn(copy.Players[0], opponent: true));
            Assert.True(again.TurnState!.LostLifeLastTurn(again.Players[0], opponent: true));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(opponent, 3);
        Assert.True(seen);
        Assert.Equal(1, Plus(bear));
    }

    [Fact]
    public async Task ASaveInTheNextUpkeepRemembersTheTurnBefore()
    {
        static LiveTable Position() => LiveTable.Create(
            new Seat(Hand: ["Shock"], Battlefield: ["Mountain", "Feast on the Fallen", "Grizzly Bears"]), new Seat());
        var table = Position();
        using var game = table.Facade;
        var shock = table.In(table.Alice, ZoneType.Hand, "Shock");
        var bear = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        table.PreferTargets.Add(table.Bob.Id);
        table.PreferTargets.Add(bear.InstanceId);
        GameSnapshot? between = null, upkeep = null;
        await table.RunAsync(prompt =>
        {
            if (!table.AliceTurn && game.LiveStack.Top is TriggeredAbility) upkeep ??= game.SaveSnapshot();
            if (table.AliceTurn && table.Bob.LifeTotal < 20) between ??= game.SaveSnapshot();
            return prompt.LegalActions?.CastableCardIds.Contains(shock.InstanceId) == true ? LiveTable.Cast(shock) : null;
        }, maxTurns: 2);
        Assert.Empty(table.Problems);
        Assert.Equal(1, Plus(bear));
        Assert.NotNull(upkeep);
        Assert.NotNull(between);
        using (var replay = await Replay(between))
            Assert.Equal(2, replay.Bob.LifeLostThisTurn);
        using (var replay = await Replay(upkeep))
        {
            var firing = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            Assert.True(firing.InterveningIf!());
            Assert.True(replay.Game.Services.TurnState.LostLifeLastTurn(replay.Alice, opponent: true));
        }
        using var finished = await Replay(game.SaveSnapshot());
        Assert.Equal(1, Plus(finished.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(c => c.Name == "Grizzly Bears")));

        static Task<GameFacade> Replay(GameSnapshot snapshot) =>
            GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
    }

    // CR 107.1b: a negative power lowers the total.
    [Theory]
    [InlineData(-4, false)]
    [InlineData(-3, true)]
    public async Task NegativePowerLowersTheTotal(int change, bool fires)
    {
        using var game = Seats(4);
        var janeway = (Permanent)game.Place(game.Alice, "Hologram Janeway");
        new WatchedCreatureFixtures.Creature(Power: 6).Place(game, game.Alice);
        var weak = Bear(game, game.Alice);
        game.Services.Effects.Register(PtEffects.Pump(weak, change, 0, DurationDef.UntilEndOfTurn));
        game.Script(game.Alice).QueueTargets([janeway]);
        await Declare(game, game.Alice, (janeway, game.Players[3]));
        Assert.Equal(fires, HasFired(game, janeway));
    }

    // A bot asks the printed "if" before any event. Ephara's asks the turn before, so it has an answer there too.
    [Fact]
    public void TheIfOfEpharaCanBeAskedBeforeAnyEvent()
    {
        using var game = Seats(2);
        var ability = ((Permanent)game.Place(game.Alice, "Ephara, God of the Polis")).Abilities.OfType<TriggeredAbility>().Single();
        Assert.True(ability.SourceAlreadyFailsItsIf);
        game.Enter(game.Alice, "Grizzly Bears");
        game.Services.TurnState.ClosePreviousTurn(game.Players);
        Assert.False(ability.SourceAlreadyFailsItsIf);
    }
}
