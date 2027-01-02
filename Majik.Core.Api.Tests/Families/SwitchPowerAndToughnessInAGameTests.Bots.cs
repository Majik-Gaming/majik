using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SwitchPowerAndToughnessInAGameTests
{
    [Theory, InlineData(false), InlineData(true)]
    public async Task ThreeSwitchSpellsResolveInASeededFourBotGame(bool aliceUsesClient)
    {
        const int seed = 7651;
        var seat = new TestSeat(Deck: Enumerable.Repeat("Wastes", 10).ToArray());
        using var game = new TestGame(seat, seat, seat, dave: seat, seed: seed, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == aliceUsesClient
                ? BotSeat.Create(player, "Midrange", seed + i, "heuristic")
                : new HeuristicBotAgent());
        }

        var face = game.Place(game.Alice, "About Face", ZoneType.Hand);
        var image = game.Place(game.Bob, "Twisted Image", ZoneType.Hand);
        var inside = game.Place(game.Carol, "Inside Out", ZoneType.Hand);
        game.Place(game.Alice, "Mountain");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Bob, "Island");
        game.Place(game.Bob, "Storm Crow");
        game.Place(game.Carol, "Island");
        game.Place(game.Carol, "Island");
        game.Place(game.Carol, "Horned Turtle");
        var wall = game.Place(game.Players[^1], "Wall of Stone");
        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<CardMovedEvent>();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 45).WaitAsync(HangGuard.Bound);

        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.All(new[] { face, image, inside }, card => Assert.Contains(casts, cast => cast.Spell.Card == card));
        var cast = Assert.Single(casts, cast => cast.Spell.Card == face);
        var switchSpell = Assert.IsType<Majik.Core.Spells.Spell>(cast.Spell);
        Assert.Same(wall, Assert.Single(switchSpell.ChosenTargets));
        Assert.Contains(moves, move => move.Card == wall && move.ToZone == ZoneType.Graveyard);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task BotsHoldAWastedSwitchThenUseItAsRemoval(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = game.Place(you, "About Face", ZoneType.Hand);
        var foe = (Permanent)game.Place(game.Bob, "Horned Turtle");
        var friend = (Permanent)game.Place(you, "Horned Turtle");
        friend.MarkDamage(2);
        game.AddMana(you, "R");
        var bot = SeatBot(game, client);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        foe.MarkDamage(2);
        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, foe.Zone);
        Assert.Equal(ZoneType.Battlefield, friend.Zone);
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task BotsTakeANeutralCantrip(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var spell = game.Place(you, "Twisted Image", ZoneType.Hand);
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        game.Place(game.Bob, "Horned Turtle");
        var draws = game.Record<CardDrawnEvent>();
        game.AddMana(you, "U");
        var bot = SeatBot(game, client);

        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Same(you, Assert.Single(draws).Player);
        Assert.Equal((2, 2), Pair(bear));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task BotsUseATapSwitchToKillOnlyTheOpposingCreature(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var source = (Permanent)game.Place(you, "Dwarven Thaumaturgist");
        source.ClearSummoningSickness();
        var friend = (Permanent)game.Place(you, "Horned Turtle");
        var foe = (Permanent)game.Place(game.Bob, "Horned Turtle");
        friend.MarkDamage(2);
        var bot = SeatBot(game, client);
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        foe.MarkDamage(2);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.True(source.IsTapped);
        Assert.Equal(ZoneType.Graveyard, foe.Zone);
        Assert.True(friend.IsPresentOnBattlefield);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task BotsIncreaseUnblockedDamageWithoutUndoingTheirOwnSwitch(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you, StepStateType.DeclareBlockers);
        var attacker = (Permanent)game.Place(you, "Horned Turtle");
        attacker.ClearSummoningSickness();
        using (game.Game.EnterScope())
        {
            LiveAttack.Declare(you, game.Bob, attacker);
            attacker.Tap();
            game.Context(you).Combat!.DeclareBlockers([]);
        }

        game.Place(you, "About Face", ZoneType.Hand);
        game.Place(you, "About Face", ZoneType.Hand);
        game.AddMana(you, "RR");
        var bot = SeatBot(game, client);

        var play = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, play));
        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await game.ResolveAsync();

        Assert.Equal((4, 1), Pair(attacker));
        Assert.Equal(1, you.Zones.Hand.Count);
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task BotsReserveTheLastDrawWhenAnotherDrawIsPending(bool client)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Island", "Island"]), new TestSeat(), new TestSeat(), dave: new TestSeat());
        var you = game.Alice;
        game.SetTurn(you);
        var foe = (Permanent)game.Place(game.Bob, "Horned Turtle");
        foe.MarkDamage(2);
        var opt = game.Place(you, "Opt", ZoneType.Hand);
        game.Place(you, "Twisted Image", ZoneType.Hand);
        game.AddMana(you, "UU");
        Assert.True(await game.CastAsync(you, opt));
        var bot = SeatBot(game, client);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
    }

    [Theory, InlineData(true), InlineData(false)]
    public async Task BotsWaitForAnAnnouncedSwitchMode(bool client)
    {
        using var game = Table.New(Variant.Plain, ScenarioKit.Library, atLeast: 4);
        var you = game.Alice;
        game.SetTurn(you);
        var foe = (Permanent)game.Place(game.Bob, "Horned Turtle");
        foe.MarkDamage(2);
        var reflection = game.Place(you, "Twisted Reflection", ZoneType.Hand);
        game.Place(you, "About Face", ZoneType.Hand);
        game.AddMana(you, "1U");
        game.Script(you).QueueMode(1);
        game.Script(you).QueueTargets([foe]);
        Assert.True(await game.CastAsync(you, reflection));
        game.AddMana(you, "R");
        var bot = SeatBot(game, client);

        Assert.IsType<PriorityAction.PassAction>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, foe.Zone);
    }

    private static IPlayerAgent SeatBot(TestGame game, bool client)
    {
        var you = game.Alice;
        IPlayerAgent bot = client ? BotSeat.Create(you, "Midrange", seed: 7650, strategy: "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        return bot;
    }
}
