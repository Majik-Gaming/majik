using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class WaitingTriggerDepartureInAGameTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task VisionaryTriggerFollowsItsControllerThroughConcession(bool onStack, bool controllerLeaves)
    {
        var table = LiveTable.Create(new Seat(), new Seat(Graveyard: ["Elvish Visionary"]), new Seat());
        using var game = table.Facade;
        var source = (Card)table.In(table.Bob, ZoneType.Graveyard, "Elvish Visionary");
        game.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Battlefield, table.Carol);
        var waiting = Assert.Single(game.Triggers.QueuedSince(0));
        Assert.Same(table.Carol, waiting.Controller);
        Assert.Same(table.Bob, source.Owner);
        var draws = new List<CardDrawnEvent>();
        game.EventBus.Subscribe<CardDrawnEvent>(draws.Add);

        if (onStack)
        {
            await game.StartAsync().WaitAsync(HangGuard.Bound);
            Assert.Same(waiting, Assert.Single(game.LiveStack.GetAll()));
        }

        var leaving = controllerLeaves ? table.Carol : table.Bob;
        var next = new TaskCompletionSource<PromptDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var prompts = game.SubscribePrompts(p => next.TrySetResult(p));
        await game.ConcedeAsync(leaving.Id).WaitAsync(HangGuard.Bound);
        if (!onStack) await game.StartAsync().WaitAsync(HangGuard.Bound);
        var priority = await next.Task.WaitAsync(HangGuard.Bound);

        Assert.True(leaving.HasLost);
        Assert.Equal(controllerLeaves ? ZoneType.Exile : ZoneType.None, source.Zone);
        Assert.Equal(0, game.Triggers.PendingCount);
        if (controllerLeaves)
            Assert.Empty(game.LiveStack.GetAll());
        else
            Assert.Same(waiting, Assert.Single(game.LiveStack.GetAll()));

        Assert.Equal(table.Alice.Id, priority.PlayerId);
        await PassAsync(game, priority.PlayerId);
        await PassAsync(game, (controllerLeaves ? table.Bob : table.Carol).Id);

        if (controllerLeaves)
            Assert.Empty(draws);
        else
            Assert.Same(table.Carol, Assert.Single(draws).Player);
    }

    [Fact]
    public async Task SurvivorOrdersTheBatchAndChoosesALegalTargetAfterDeparture_ReplaysThroughResolution()
    {
        static LiveTable Position()
        {
            var table = LiveTable.Create(
                new Seat(Battlefield: ["Grizzly Bears"]),
                new Seat(Battlefield: ["Hill Giant"], Graveyard: ["Ravenous Chupacabra", "Elvish Visionary", "Wall of Omens"]),
                new Seat());
            table.KeepOpeningHands = true;
            using (table.Facade.Zones.Simultaneously())
            {
                EnterUnder(table, "Ravenous Chupacabra", table.Carol);
                EnterUnder(table, "Elvish Visionary", table.Carol);
                EnterUnder(table, "Wall of Omens", table.Bob);
            }
            return table;
        }

        var table = Position();
        using var game = table.Facade;
        var firings = game.Triggers.QueuedSince(0);
        Assert.Equal(3, firings.Count);
        Assert.Equal(2, firings.Count(t => ReferenceEquals(t.Controller, table.Carol)));
        var bear = table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears");
        var destroyedBeforeDraw = false;
        GameSnapshot? waitingForOrder = null;
        game.EventBus.Subscribe<CardDrawnEvent>(draw =>
        {
            if (ReferenceEquals(draw.Player, table.Carol)) destroyedBeforeDraw = bear.Zone == ZoneType.Graveyard;
        });
        await game.ConcedeAsync(table.Bob.Id).WaitAsync(HangGuard.Bound);
        table.OrderAnswer = prompt =>
        {
            Assert.Equal(table.Carol.Id, prompt.PlayerId);
            var offered = prompt.TriggerOptions!;
            Assert.Equal(new[] { "Ravenous Chupacabra", "Elvish Visionary" }, offered.Select(o => o.SourceName));
            waitingForOrder = game.SaveSnapshot();
            return new OrderTriggersCommand(offered.Reverse().Select(o => o.TriggerId).ToArray());
        };
        table.TargetAnswer = prompt =>
        {
            Assert.Equal(table.Carol.Id, prompt.PlayerId);
            Assert.Equal(bear.InstanceId, Assert.Single(prompt.Candidates!).InstanceId);
            return new ChooseTargetsCommand([bear.InstanceId]);
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.True(destroyedBeforeDraw);
        Assert.Single(table.Prompts, p => p.TriggerOptions is not null);
        Assert.Single(table.Prompts, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        Assert.Equal(8, table.Carol.Zones.Hand.GetCards().Count());
        Assert.All(firings, firing => Assert.True(((Card)firing.Source).HasLeftTheGame));

        using (var atOrder = await Replay(Assert.IsType<GameSnapshot>(waitingForOrder)))
        {
            Assert.True(atOrder.Bob.HasLost);
            Assert.Empty(atOrder.LiveStack.GetAll());
            var reoffered = atOrder.RemoteAgentOf(atOrder.Seats[2].Id).PendingPayload!.TriggerOptions!;
            Assert.Equal(new[] { "Ravenous Chupacabra", "Elvish Visionary" }, reoffered.Select(o => o.SourceName));
        }

        using var restored = await Replay(game.SaveSnapshot());
        Assert.Single(restored.Game.Departures);
        Assert.True(restored.Bob.HasLost);
        Assert.Equal(8, restored.Seats[2].Zones.Hand.GetCards().Count());
        Assert.Contains(restored.Alice.Zones.Graveyard.GetCards(), c => c.Name == "Grizzly Bears");
        Assert.Empty(restored.LiveStack.GetAll());
        Assert.Equal(0, restored.Triggers.PendingCount);

        static Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
            return GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        }
    }

    [Fact]
    public async Task ATriggerAlreadyTargetingTheDepartingPlayerStaysOnStackAndLosesItsTarget()
    {
        var table = LiveTable.Create(new Seat(), new Seat(Graveyard: ["Kitesail Freebooter"], Hand: ["Shock"]),
            new Seat());
        using var game = table.Facade;
        var source = EnterUnder(table, "Kitesail Freebooter", table.Carol);
        var offers = new TaskCompletionSource<PromptDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (game.SubscribePrompts(p => offers.TrySetResult(p)))
            await game.StartAsync().WaitAsync(HangGuard.Bound);
        var offer = await offers.Task.WaitAsync(HangGuard.Bound);
        Assert.Equal(table.Carol.Id, offer.PlayerId);
        Assert.Contains(nameof(ChooseTargetsCommand), offer.ExpectedKinds);
        await game.SubmitAsync(new ChooseTargetsCommand([table.Bob.Id]) { PlayerId = table.Carol.Id })
            .WaitAsync(HangGuard.Bound);
        var firing = Assert.IsAssignableFrom<ITriggeredAbility>(Assert.Single(game.LiveStack.GetAll()));
        Assert.Same(source, firing.Source);

        var next = new TaskCompletionSource<PromptDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var prompts = game.SubscribePrompts(p => next.TrySetResult(p));
        await game.ConcedeAsync(table.Bob.Id).WaitAsync(HangGuard.Bound);
        var priority = await next.Task.WaitAsync(HangGuard.Bound);
        Assert.Same(firing, Assert.Single(game.LiveStack.GetAll()));
        Assert.True(source.HasLeftTheGame);

        await PassAsync(game, priority.PlayerId);
        await PassAsync(game, table.Carol.Id);

        Assert.Empty(game.LiveStack.GetAll());
        Assert.Empty(table.Carol.Zones.Exile.GetCards());
        Assert.DoesNotContain(game.Log.Actions, entry => entry.Command is ChooseFromRevealedCommand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DelayedReturnFollowsYorionsTriggerController(bool controllerLeaves)
    {
        var table = LiveTable.Create(new Seat(), new Seat(Graveyard: ["Yorion, Sky Nomad"]),
            new Seat(Battlefield: ["Grizzly Bears"]));
        using var game = table.Facade;
        var source = EnterUnder(table, "Yorion, Sky Nomad", table.Carol);
        var bear = table.In(table.Carol, ZoneType.Battlefield, "Grizzly Bears");
        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (concession is not null || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || bear.Zone != ZoneType.Exile) return false;
            var delayed = Assert.Single(game.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
            Assert.Same(source, delayed.Source);
            Assert.Same(table.Carol, delayed.Controller);
            concession = game.ConcedeAsync((controllerLeaves ? table.Carol : table.Bob).Id);
            return true;
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        await Assert.IsAssignableFrom<Task>(concession).WaitAsync(HangGuard.Bound);
        Assert.Equal(controllerLeaves ? ZoneType.None : ZoneType.Battlefield, bear.Zone);
        Assert.DoesNotContain(game.Triggers.WaitingOrDelayed, a => a is DelayedTriggeredAbility);
    }

    [Fact]
    public async Task AWaitingTriggerFromAStolenTokenCopySurvivesItsOwnersConcession()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Soul Warden"], Hand: ["Grizzly Bears"]),
            new Seat(), new Seat());
        using var game = table.Facade;
        var original = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Soul Warden");
        var copy = Assert.Single(TokenFactory.CreateCopies(original, table.Bob));
        Assert.True(copy.IsToken);
        Assert.Same(table.Bob, copy.Owner);
        copy.ChangeController(table.Carol);
        var bear = table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        game.Zones.MoveCard(bear, ZoneType.Hand, ZoneType.Battlefield);
        var firing = Assert.Single(game.Triggers.QueuedSince(0), a => ReferenceEquals(a.Source, copy));
        Assert.Same(table.Carol, firing.Controller);

        await game.ConcedeAsync(table.Bob.Id).WaitAsync(HangGuard.Bound);
        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.True(copy.HasLeftTheGame);
        Assert.Equal(21, table.Carol.LifeTotal);
    }

    // CR 603.6c, 603.10a, 800.4a: the owner's departure itself is the event, read from the permanent's last known information.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartureThatTriggersTheLeavingPermanent_IsItsLastControllers(bool stolen)
    {
        var table = LiveTable.Create(new Seat(), new Seat(Graveyard: ["Thragtusk"]), new Seat());
        using var game = table.Facade;
        var source = EnterUnder(table, "Thragtusk", stolen ? table.Carol : table.Bob);

        await game.ConcedeAsync(table.Bob.Id).WaitAsync(HangGuard.Bound);
        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.True(source.HasLeftTheGame);
        var tokens = game.Seats.SelectMany(p => p.Zones.Battlefield.GetCards()).OfType<Permanent>().Where(p => p.IsToken).ToList();
        if (!stolen)
        {
            Assert.Empty(tokens);
            return;
        }
        var beast = Assert.IsType<Creature>(Assert.Single(tokens));
        Assert.Same(table.Carol, beast.Controller);
        Assert.Equal((3, 3), (beast.Power, beast.Toughness));
        Assert.Equal(25, table.Carol.LifeTotal);
    }

    private static Card EnterUnder(LiveTable table, string name, Player controller)
    {
        var card = (Card)table.In(table.Bob, ZoneType.Graveyard, name);
        table.Facade.Zones.MoveCard(card, ZoneType.Graveyard, ZoneType.Battlefield, controller);
        return card;
    }

    private static Task PassAsync(GameFacade game, Guid playerId) =>
        game.SubmitAsync(new PassPriorityCommand { PlayerId = playerId }).WaitAsync(HangGuard.Bound);
}
