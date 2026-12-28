using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SelfOrAnotherEntrantReplayTests
{
    [Fact]
    public async Task AWaitingGroupPlacementResolvesOnTheForkAfterTheSourceLeaves()
    {
        using var game = new TestGame(carol: new TestSeat(), dave: new TestSeat());
        var friend = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var mccoy = (Permanent)game.Enter(game.Alice, "McCoy, Not a Bricklayer");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var fork = SandboxGame.From(game.Players, new GameRandom(703), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            var copy = (Permanent)fork.State.CardMap[friend.InstanceId];
            fork.Game.Services.Zones.MoveCardTo(fork.State.CardMap[mccoy.InstanceId], ZoneType.Exile);
            await fork.Driver.PriorityRoundAsync();
            Assert.Equal(1, copy.Counters.Count(CounterType.PlusOnePlusOne));
        }

        Assert.Equal(ZoneType.Battlefield, mccoy.Zone);
        Assert.Equal(0, friend.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(1, game.Services.Stack.Count);
        await game.ResolveAsync();
        Assert.Equal(1, friend.Counters.Count(CounterType.PlusOnePlusOne));
    }

    // CR 602.2b, 601.2h. Each game sacrifices the Food its own player chose, and neither sees the other's answer.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AForkMadeDuringTheChoiceOfAFoodSacrificesTheOtherOne(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);
        var spot = (Permanent)game.Enter(game.Alice, "Spot, Felis catus");
        await game.ResolveAsync();
        game.Enter(game.Alice, "Oketra's Monument");
        await game.ResolveAsync();
        var foods = Foods(game.Alice);
        Assert.Equal(2, foods.Length);
        var artifact = game.Place(game.Bob, "Ornithopter");
        game.AddMana(game.Alice, "4");

        SandboxGame? fork = null;
        var forked = new ScriptedAgent { PlainAnswers = true };
        game.Script(game.Alice).QueueChoice(offered =>
        {
            Assert.Equal(foods.Select(food => food.InstanceId).Order(), offered.Cast<Permanent>().Select(food => food.InstanceId).Order());
            var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            fork = SandboxGame.From(game.Players, new GameRandom(703),
                player => player.Id == game.Alice.Id ? forked : new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
            return [foods[0]];
        });
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(spot.Abilities.OfType<ActivatedAbility>()), artifact));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, artifact.Zone);
        Assert.Same(foods[1], Assert.Single(Foods(game.Alice)));

        Assert.NotNull(fork);
        using (fork.Driver.Open())
        {
            var you = fork.State.PlayerFor(game.Alice);
            var twin = (Permanent)fork.State.CardMap[spot.InstanceId];
            var target = fork.State.CardMap[artifact.InstanceId];
            Assert.Equal(2, Foods(you).Length);
            Assert.Equal(ZoneType.Battlefield, target.Zone);
            forked.QueueTargets([target]);
            forked.QueueChoice(_ => [fork.State.CardMap[foods[1].InstanceId]]);
            Assert.True(await fork.Driver.ActAsync(you,
                new PriorityAction.ActivateAbility(Assert.Single(twin.Abilities.OfType<ActivatedAbility>()), [target])));
            await fork.Driver.PriorityRoundAsync();
            Assert.Equal(ZoneType.Graveyard, target.Zone);
            Assert.Same(fork.State.CardMap[foods[0].InstanceId], Assert.Single(Foods(you)));
        }

        Assert.Same(foods[1], Assert.Single(Foods(game.Alice)));

        static Permanent[] Foods(Player player) =>
            [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.Name == "Food Token")];
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SpotsEntryTriggerReplaysTheSameFoodAtTheSamePoint(int seats)
    {
        const string spot = "Spot, Felis catus";
        const int seed = 327;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var source = table.In(table.Alice, ZoneType.Hand, spot);
        GameSnapshot? saved = null;
        string? resolved = null;
        table.CancelPrompt = _ =>
        {
            if (saved is null && source.Zone == ZoneType.Battlefield && live.LiveStack.Count == 1)
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
            if (saved is not null && live.LiveStack.Count == 0)
                resolved ??= StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);
            return false;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(source)));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(resolved);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade).WaitAsync(HangGuard.Bound);
        Assert.Equal(1, replay.LiveStack.Count);
        for (var pass = 0; pass < seats && replay.LiveStack.Count > 0; pass++)
        {
            var seat = replay.Seats.First(player => replay.RemoteAgentOf(player.Id).HasPending);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(0, replay.LiveStack.Count);
        Assert.Single(replay.Seats[0].Zones.Battlefield.CardsView, card => card.Name == "Food Token");
        Assert.Equal(resolved, StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        LiveTable Position()
        {
            var first = new Seat(Hand: [spot], Battlefield: ["Plains", "Plains", "Plains"]);
            var game = seats == 2
                ? LiveTable.Create(first, new Seat())
                : LiveTable.Create(first, new Seat(), new Seat(), new Seat());
            game.KeepOpeningHands = true;
            return game;
        }
    }
}
