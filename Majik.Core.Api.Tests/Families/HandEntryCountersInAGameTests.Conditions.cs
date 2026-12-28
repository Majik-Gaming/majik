using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the riders' conditions read: the permanent as it would exist on the battlefield (CR 614.12).</summary>
public sealed partial class HandEntryCountersInAGameTests
{
    // An effect already on the battlefield that makes the ship a creature on its controller's turn applies to the entrant.
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task AShipThatWouldEnterAsACreatureGetsBothKinds(int seats, bool yourTurn)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Scott);
        game.Place(you, "Bello, Bard of the Brambles");
        StockLands(game, 2);
        if (!yourTurn) game.SetTurn(game.Bob, StepStateType.End);
        var ship = (Permanent)game.Place(you, Ship, ZoneType.Hand);

        await PutWithScott(game, source, ship);

        Assert.Equal(yourTurn ? 2 : 0, ship.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, ship.Counters.Count(CounterType.Charge));
    }

    // CR 616.1e-f: charge counters from another replacement, applied first, make the ship a creature for this one.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChargeFromAnotherReplacementCountsOnlyWhenItIsAppliedFirst(int seats)
    {
        var growth = new List<int>();
        foreach (var order in new[] { 0, 1 })
        {
            using var game = Open(seats);
            var you = game.Alice;
            var source = (Permanent)game.Place(you, Scott);
            StockLands(game, 2);
            var ship = (Permanent)game.Place(you, Ship, ZoneType.Hand);
            game.Services.Replacements.Register(new EntersWithCountersReplacement(ship, CounterType.Charge, 3));
            game.Script(you).QueueReplacementOrder(order);

            await PutWithScott(game, source, ship);

            Assert.Equal(5, ship.Counters.Count(CounterType.Charge));
            growth.Add(ship.Counters.Count(CounterType.PlusOnePlusOne));
        }
        Assert.Equal([0, 2], growth.Order());
    }

    // CR 616.1f, 722.2b: with this effect's charge counters the ship, or a copy of one, would enter as a creature, and the
    // replacements that ask for a creature apply next. One charge counter short of its symbol, they do not.
    [Theory]
    [InlineData(2, false, 3)]
    [InlineData(4, false, 3)]
    [InlineData(2, true, 3)]
    [InlineData(4, true, 3)]
    [InlineData(2, false, 2)]
    [InlineData(4, true, 2)]
    public async Task TheChargedShipIsACreatureForTheNextReplacement(int seats, bool copied, int lands)
    {
        foreach (var other in new[] { "Containment Priest", "Grumgully, the Generous" })
        {
            using var game = Open(seats);
            var you = game.Alice;
            var source = (Permanent)game.Place(you, Scott);
            StockLands(game, lands);
            game.Place(you, other);
            var original = game.Place(game.Bob, Ship);
            var ship = (Permanent)game.Place(you, copied ? "Phyrexian Metamorph" : Ship, ZoneType.Hand);
            if (copied) game.Script(you).QueueFromPile(cards => Assert.Single(cards, card => card == original));

            await PutWithScott(game, source, ship);

            var creature = lands >= 3;
            var exiled = creature && other == "Containment Priest";
            Assert.Equal(exiled ? ZoneType.Exile : ZoneType.Battlefield, ship.Zone);
            Assert.Equal(exiled ? 0 : lands, ship.Counters.Count(CounterType.Charge));
            Assert.Equal(creature && !exiled ? 1 : 0, ship.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }

    // CR 707.2: counters aren't copied, so the copy of a ship flying on five charge counters is no creature.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAnAnimatedShipIsJudgedWithoutItsCounters(int seats)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Scott);
        StockLands(game, 2);
        var original = (Permanent)game.Place(game.Bob, Ship);
        original.Counters.Add(CounterType.Charge, 5);
        Assert.True(original.IsEffectivelyCreature());
        var clone = (Permanent)game.Place(you, "Clone", ZoneType.Hand);
        game.Script(you).QueueFromPile(cards => Assert.Single(cards, card => card == original));

        await PutWithScott(game, source, clone);

        Assert.Equal(0, clone.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, clone.Counters.Count(CounterType.Charge));
    }

    // CR 614.16, 704.5f: the bots weigh the counters the board would leave, so an X creature isn't put in to die.
    [Theory]
    [InlineData(2, false, true)]
    [InlineData(2, true, true)]
    [InlineData(4, false, true)]
    [InlineData(4, true, true)]
    [InlineData(4, false, false)]
    [InlineData(4, true, false)]
    public async Task BothBotsKeepAnXCreatureWhenCountersCannotBePut(int seats, bool shipped, bool prohibited)
    {
        using var game = Open(seats);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Scott);
        StockLands(game, 2);
        if (prohibited) game.Place(game.Bob, "Solemnity");
        var serpent = (Permanent)game.Place(you, "Stonecoil Serpent", ZoneType.Hand);
        game.SetAgent(you, shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent());
        // Not its own main phase, in which it could cast the creature from its lands instead.
        game.SetTurn(game.Bob, StepStateType.End);
        source.ClearSummoningSickness();
        game.AddMana(you, "6");

        Assert.True(await game.ActivateAsync(you, Ability(source)));
        await game.ResolveAsync();

        Assert.Equal(prohibited ? ZoneType.Hand : ZoneType.Battlefield, serpent.Zone);
    }
}
