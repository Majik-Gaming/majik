using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ShuffleRedrawInAGameTests
{
    private const string Echo = "Echo of Eons";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public async Task BothCastsFinishAllMovesAndShufflesBeforeApnapDraws(int seats)
    {
        using var game = NewTable(seats);
        Stock(game);
        foreach (var player in game.Players.Skip(1))
            game.Place(player, "Forest", ZoneType.Hand);
        foreach (var player in game.Players)
            game.Place(player, "Mountain", ZoneType.Graveyard);
        var wheel = game.Place(game.Alice, Echo, ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        var batches = game.Record<CardsMovedTogetherEvent>();
        var discards = game.Record<DiscardedEvent>();
        var order = new List<string>();
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ =>
        {
            Assert.Equal(ZoneType.Stack, wheel.Zone);
            order.Add("shuffle");
        });
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => order.Add("draw"));

        game.AddMana(game.Alice, "4UU");
        Assert.True(await game.CastAsync(game.Alice, wheel));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, wheel.Zone);
        var moved = Assert.Single(batches, e => e.Moves.Moves.Any(move => move.ToZone == ZoneType.Library));
        Assert.Equal(2 * seats - 1, moved.Moves.Moves.Count);
        Assert.All(moved.Moves.Moves, move =>
        {
            Assert.NotSame(wheel, move.Card);
            Assert.True(move.FromZone is ZoneType.Graveyard or ZoneType.Hand);
            if (move.FromZone == ZoneType.Hand)
            {
                var otherView = EventPayloadBuilder.Build(move, game.Alice);
                Assert.True(otherView.GetProperty("hidden").GetBoolean());
                Assert.False(otherView.TryGetProperty("cardName", out _));
            }
        });

        await Flashback(game, wheel);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, wheel.Zone);
        Assert.Empty(discards);
        var apnap = game.Players.SelectMany(player => Enumerable.Repeat(player, 7));
        Assert.Equal(apnap.Concat(apnap), draws.Select(e => e.Player));
        var steps = Enumerable.Repeat("shuffle", seats).Concat(Enumerable.Repeat("draw", seats * 7));
        Assert.Equal(steps.Concat(steps), order);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public async Task CounteredFlashbackExilesWithoutWheeling(int seats)
    {
        using var game = NewTable(seats);
        var wheel = game.Place(game.Alice, Echo, ZoneType.Graveyard);
        var shuffles = game.Record<LibraryShuffledEvent>();
        await Flashback(game, wheel);
        await ScenarioKit.Cast(game, game.Bob, "Counterspell", "UU", game.Services.Stack.Top!);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, wheel.Zone);
        Assert.Empty(shuffles);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public async Task CopyWithAnotherControllerShufflesEvenEmptyZones(int seats)
    {
        using var game = NewTable(seats);
        Stock(game);
        var wheel = game.Place(game.Alice, Echo, ZoneType.Hand);
        var shuffles = game.Record<LibraryShuffledEvent>();
        var draws = game.Record<CardDrawnEvent>();
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(_ => Assert.Equal(ZoneType.Stack, wheel.Zone));
        game.AddMana(game.Alice, "4UU");
        Assert.True(await game.CastAsync(game.Alice, wheel));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        await game.ResolveAsync();

        Assert.Equal(game.Players.Concat(game.Players), shuffles.Select(e => e.Player));
        Assert.Equal(game.Players.SelectMany(p => Enumerable.Repeat(p, 7))
            .Concat(game.Players.SelectMany(p => Enumerable.Repeat(p, 7))), draws.Select(e => e.Player));
        Assert.Equal(ZoneType.Graveyard, wheel.Zone);
    }

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    [SecondEffectCase]
    public async Task EachMoveAndDrawCanBeReplaced()
    {
        using var game = NewTable(4);
        Stock(game);
        var diverted = game.Place(game.Alice, "Island", ZoneType.Graveyard);
        game.Services.Replacements.Register(new LambdaReplacement<DrawCardIntent>(
            (draw, _) => draw.Player == game.Bob, (_, _) => null, oneShot: true));
        game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
            (move, _) => move.Card == diverted && move.ToZone == ZoneType.Library,
            (move, _) => move with { ToZone = ZoneType.Exile }, oneShot: true));
        var draws = game.Record<CardDrawnEvent>();
        var shuffles = game.Record<LibraryShuffledEvent>();
        await ScenarioKit.Cast(game, game.Alice, Echo, "4UU");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, diverted.Zone);
        Assert.Equal(4, shuffles.Count);
        Assert.Equal(27, draws.Count);
        Assert.Equal(6, draws.Count(e => e.Player == game.Bob));
    }

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public async Task InstantSpeedCopyStillStartsWithActivePlayer()
    {
        using var game = NewTable(4);
        Stock(game);
        game.SetTurn(game.Carol!);
        var fixture = CardDefinition.Instant("Wheel fixture", "{U}")
            .Spell(static _ => { }, new EffectDef.ShuffleRedraw(new Drawers.Each(DamagedPlayers.Each),
                ShuffleSources.HandAndGraveyard, 7)).Build();
        var card = game.Place(game.Alice, DefinitionBuild.Build(fixture, game.Alice), ZoneType.Hand);
        var order = new List<(string Action, Player Player)>();
        game.Services.EventBus.Subscribe<LibraryShuffledEvent>(e => order.Add(("shuffle", e.Player)));
        game.Services.EventBus.Subscribe<CardDrawnEvent>(e => order.Add(("draw", e.Player)));
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(e =>
        {
            if (e.StackObject is ITriggeredAbility trigger) order.Add(("stack", trigger.Controller));
        });

        // Each watcher sees the next player's actions, so encounter order differs from stack order.
        var observed = game.Players.Skip(1).Append(game.Alice);
        foreach (var (controller, next) in game.Players.Zip(observed))
        {
            var watcher = game.Place(controller, new Artifact("Wheel watcher", ""));
            Watch(new EventTriggerCondition<LibraryShuffledEvent>((e, _) => e.Player == next));
            Watch(new EventTriggerCondition<CardDrawnEvent>((e, _) => e.Player == next));

            void Watch(ITriggerCondition condition)
            {
                var ability = new TriggeredAbility(watcher, controller, condition,
                    effects: [Effect.WithContext("Observe wheel", static _ => { })]);
                watcher.AddAbility(ability);
                game.Services.Triggers.RegisterTriggeredAbility(ability);
            }
        }

        game.AddMana(game.Alice, "U");
        Assert.True(await game.CastAsync(game.Alice, card));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        await game.ResolveAsync();

        Player[] apnap = [game.Carol!, game.Players[3], game.Alice, game.Bob];
        var steps = apnap.Select(p => ("shuffle", p))
            .Concat(apnap.SelectMany(p => Enumerable.Repeat(("draw", p), 7)))
            .Concat(apnap.SelectMany(p => Enumerable.Repeat(("stack", p), 8)));
        Assert.Equal(steps.Concat(steps), order);
    }

    [Fact]
    public async Task ShortLibrariesLoseTogetherAfterOtherSeatsDraw()
    {
        using var game = NewTable(4);
        game.Place(game.Alice, "Island", ZoneType.Library);
        game.Place(game.Bob, "Mountain", ZoneType.Library);
        foreach (var player in game.Players.Skip(2))
            for (var i = 0; i < 8; i++) game.Place(player, "Forest", ZoneType.Library);
        var draws = game.Record<CardDrawnEvent>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ =>
        {
            Assert.False(game.Alice.HasLost);
            Assert.False(game.Bob.HasLost);
        });
        await ScenarioKit.Cast(game, game.Alice, Echo, "4UU");
        await game.ResolveAsync();
        Assert.Equal(16, draws.Count);
        Assert.True(game.Alice.HasLost);
        Assert.True(game.Bob.HasLost);
        Assert.All(game.Players.Skip(2), p => Assert.False(p.HasLost));
    }

    [Fact]
    public async Task OneOrMoreZoneTriggersFireOnceAcrossTheBatch()
    {
        using var game = NewTable(4);
        Stock(game);
        foreach (var player in game.Players)
        {
            game.Place(player, "Island", ZoneType.Hand);
            game.Place(player, "Forest", ZoneType.Graveyard);
        }
        game.Place(game.Alice, "Mountain", ZoneType.Graveyard);
        var watcher = game.Place(game.Alice, new Artifact("Zone watcher", ""));
        var departures = 0;
        var arrivals = 0;
        Observe(Triggers.OnLeavesGraveyard((e, _) => e.Card.Owner == game.Alice), () => departures++);
        Observe(Triggers.AfterZoneChange((e, _) => e.ToZone == ZoneType.Library), () => arrivals++);

        await ScenarioKit.Cast(game, game.Alice, Echo, "4UU");
        await game.ResolveAsync();
        Assert.Equal(1, departures);
        Assert.Equal(1, arrivals);

        void Observe(ITriggerCondition condition, Action count)
        {
            var ability = new TriggeredAbility(watcher, game.Alice, new BatchedTriggerCondition(condition),
                effects: [Effect.WithContext("Observe wheel", _ => count())]);
            watcher.AddAbility(ability);
            game.Services.Triggers.RegisterTriggeredAbility(ability);
        }
    }

    [Fact]
    public async Task ASeatThatConcedesInResponseDoesNotShuffleOrDraw()
    {
        using var game = NewTable(4);
        Stock(game);
        await ScenarioKit.Cast(game, game.Alice, Echo, "4UU");
        var shuffles = game.Record<LibraryShuffledEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var leaves = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await leaves;
        Assert.True(game.Carol.HasLost);
        Assert.Equal(3, shuffles.Count);
        Assert.Equal(21, draws.Count);
        Assert.DoesNotContain(shuffles, e => e.Player == game.Carol);
        Assert.DoesNotContain(draws, e => e.Player == game.Carol);
    }

    [Fact]
    public async Task BothCastWaysCompleteInOneFullGame()
    {
        var table = LiveTable.Create(
            new Seat(Hand: [Echo], Battlefield: [.. Enumerable.Repeat("Island", 9)], Wastes: 35),
            new Seat(Wastes: 16));
        using var facade = table.Facade;
        table.KeepOpeningHands = true;
        var wheel = Assert.Single(table.Alice.Zones.Hand.CardsView, card => card.Name == Echo);
        var ends = new List<ZoneType>();
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card == wheel && move.FromZone == ZoneType.Stack) ends.Add(move.ToZone);
        });

        await table.RunAsync(p =>
        {
            var option = p.LegalActions?.CastOptions?.FirstOrDefault(o => o.CardInstanceId == wheel.InstanceId);
            return option is null ? null : new CastSpellCommand(wheel.InstanceId, [], null, null, option.Id);
        }, maxTurns: 45);

        Assert.Empty(table.Problems);
        Assert.Equal([ZoneType.Graveyard, ZoneType.Exile], ends);
        Assert.True(table.Bob.HasLost);
    }

    [Theory]
    [InlineData(false, false, 1, 6, true)]
    [InlineData(false, true, 1, 6, true)]
    [InlineData(true, false, 1, 6, true)]
    [InlineData(true, true, 1, 6, true)]
    [InlineData(false, false, 7, 6, false)]
    [InlineData(false, true, 7, 6, false)]
    [InlineData(true, false, 7, 6, false)]
    [InlineData(true, true, 7, 6, false)]
    [InlineData(false, true, 1, 1, false)]
    [InlineData(true, false, 1, 1, false)]
    public async Task BothBotsUseOnlyHandSizes(bool heuristic, bool flashback, int ownHand, int otherHand, bool casts)
    {
        using var game = NewTable(2);
        Stock(game);
        var start = flashback ? ZoneType.Graveyard : ZoneType.Hand;
        var wheel = game.Place(game.Alice, Echo, start);
        for (var i = 0; i < ownHand; i++) game.Place(game.Alice, "Hill Giant", ZoneType.Hand);
        for (var i = 0; i < otherHand; i++) game.Place(game.Bob, "Island", ZoneType.Hand);
        if (heuristic)
            for (var i = 0; i < (flashback ? 3 : 6); i++) game.Place(game.Alice, "Island");
        else
            game.AddMana(game.Alice, flashback ? "2U" : "4UU");
        IPlayerAgent bot = heuristic
            ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false));

        var action = await bot.ChoosePriorityActionAsync(game.Context(game.Alice));
        if (!casts)
        {
            Assert.False(action is PriorityAction.CastSpell cast && cast.Card == wheel);
            return;
        }
        var chosen = Assert.IsType<PriorityAction.CastSpell>(action);
        Assert.Same(wheel, chosen.Card);
        Assert.Equal(flashback, chosen.AlternativeCost is FlashbackAlternativeCost);
        Assert.True(await game.ActAsync(game.Alice, chosen));
        await game.ResolveAsync();
        Assert.Equal(flashback ? ZoneType.Exile : ZoneType.Graveyard, wheel.Zone);
    }

    private static TestGame NewTable(int seats) => seats == 4
        ? new TestGame(carol: new(), dave: new()) : new TestGame();

    private static void Stock(TestGame game)
    {
        foreach (var player in game.Players)
            for (var i = 0; i < 20; i++) game.Place(player, "Plains", ZoneType.Library);
    }

    private static async Task Flashback(TestGame game, ICard card)
    {
        game.AddMana(game.Alice, "2U");
        var cast = Assert.Single(GroupFlashbackInAGameTests.Offers(game, game.Alice, card),
            offer => offer.AlternativeCost is FlashbackAlternativeCost);
        Assert.True(await game.ActAsync(game.Alice, cast));
    }
}
