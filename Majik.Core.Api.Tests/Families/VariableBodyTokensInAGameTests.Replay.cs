using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class VariableBodyTokensInAGameTests
{
    [Fact]
    public async Task ACopyOfTheGameKeepsThePendingBodyAndTheExactDelayedOperands()
    {
        using var live = CastWithTargetsInAGameTests.Table(4);
        live.SetTurn(live.Alice);
        live.Place(live.Alice, Hellkite);
        await ScenarioKit.Cast(live, live.Alice, "Divination", "2U");

        var entry = Fork();
        using (entry.UncheckedDriver.Open())
            await entry.UncheckedDriver.PriorityRoundAsync();
        var forkToken = Assert.Single(Tokens(entry.Game.Players[0]));
        Assert.Equal((3, 3), forkToken.PrintedPowerToughness);

        Assert.Empty(Tokens(live.Alice));
        await live.ResolveAsync();
        var liveToken = Assert.Single(Tokens(live.Alice));
        Assert.Equal(forkToken.PrintedPowerToughness, liveToken.PrintedPowerToughness);
        var forkRegistration = Assert.Single(entry.Game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
        Assert.Equal(forkToken.Ref, Assert.Single(forkRegistration.About.Named).Ref);

        var afterEntry = Fork();
        var carriedToken = Assert.Single(Tokens(afterEntry.Game.Players[0]));
        var carriedRegistration = Assert.Single(afterEntry.Game.Services.Triggers.WaitingOrDelayed.OfType<DelayedTriggeredAbility>());
        Assert.Equal(liveToken.Ref, carriedToken.Ref);
        Assert.Same(carriedToken, Assert.Single(carriedRegistration.About.StillThere));
        using (afterEntry.UncheckedDriver.Open())
        {
            afterEntry.UncheckedDriver.BeginStep(StepStateType.End);
            await afterEntry.UncheckedDriver.PriorityRoundAsync();
        }
        Assert.Empty(Tokens(afterEntry.Game.Players[0]));
        Assert.Equal(ZoneType.Battlefield, liveToken.Zone);

        var checkedStack = false;

        live.Script(live.Alice).QueuePriorityAt(StepStateType.End, _ =>
        {
            var fork = Fork();
            var delayed = Assert.IsType<DelayedTriggeredAbility>(fork.Game.Services.Stack.Top);
            var copy = Assert.Single(Tokens(fork.Game.Players[0]));
            Assert.Same(copy, Assert.Single(delayed.About.StillThere));
            using (fork.UncheckedDriver.Open())
            {
                fork.Game.Services.Zones.MoveCard(copy, ZoneType.Battlefield, ZoneType.Graveyard);
                fork.UncheckedDriver.PriorityRoundAsync().GetAwaiter().GetResult();
            }
            Assert.Empty(delayed.About.StillThere);
            Assert.Equal(ZoneType.Battlefield, liveToken.Zone);
            checkedStack = true;
            return PriorityAction.Pass;
        });
        await live.BeginStepAsync(StepStateType.End);
        Assert.True(checkedStack);
        Assert.Empty(Tokens(live.Alice));

        SandboxGame Fork()
        {
            var fork = SandboxGame.From(live.Players, new GameRandom(64), _ => new ScriptedAgent { PlainAnswers = true },
                live.Services.Stack, live.Services.TurnState, live.Services.Cards!);
            Assert.True(fork.State.IsComplete);
            return fork;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASeatMayConcedeWhileTheCreatorOrdersTwoReplacements(bool creatorLeaves)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Divination"],
            Battlefield: [Hellkite, "Island", "Island", "Island", "Doubling Season"]), new Seat(), new Seat(), new Seat());
        using var game = table.Facade;
        game.Game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (_, _) => true, (intent, _) => intent with { Count = intent.Count + 1 }));
        var divination = table.In(table.Alice, ZoneType.Hand, "Divination");
        var departed = creatorLeaves ? table.Alice : game.Seats[3];
        Task? concession = null;
        table.CancelPrompt = prompt =>
        {
            if (concession is not null || prompt.ModeOptions is not { Count: >= 2 }
                || !prompt.ExpectedKinds.Contains(nameof(ChooseModeCommand))) return false;
            Assert.Equal(table.Alice.Id, prompt.PlayerId);
            concession = game.ConcedeAsync(departed.Id);
            return true;
        };
        var entries = new List<ICard>();
        var exiles = new List<ICard>();
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card is not Permanent { IsToken: true }) return;
            if (move.ToZone == ZoneType.Battlefield) entries.Add(move.Card);
            if (move.ToZone == ZoneType.Exile) exiles.Add(move.Card);
        });

        await table.RunAsync(table.InMain(() => LiveTable.Cast(divination)));
        Assert.Empty(table.Problems);
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.True(departed.HasLost);
        if (creatorLeaves)
        {
            Assert.Empty(entries);
            Assert.DoesNotContain(game.Triggers.WaitingOrDelayed, ability => ability is DelayedTriggeredAbility);
        }
        else Assert.InRange(entries.Count, 3, 4);
        Assert.True(entries.ToHashSet().SetEquals(exiles));
    }

    [Fact]
    public async Task SnapshotReplayPreservesTheDelayedFiringAndTheExile()
    {
        const int seed = 64526;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var divination = table.In(table.Alice, ZoneType.Hand, "Divination");
        GameSnapshot? atEntry = null;
        GameSnapshot? onStack = null;
        Guid firing = default;
        ObjectRef token = default;
        var exiled = new List<ObjectRef?>();
        live.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Exile && move.Card is Permanent { IsToken: true })
                exiled.Add(move.ObjectThatLeft);
        });

        await table.RunAsync(prompt =>
        {
            if (atEntry is null && live.LiveStack.Top is TriggeredAbility { TriggeringCastManaSpent: 3 })
                atEntry = live.SaveSnapshot();
            if (onStack is null && live.LiveStack.Top is DelayedTriggeredAbility waiting)
            {
                firing = waiting.Id;
                token = Assert.Single(waiting.About.Named).Ref;
                onStack = live.SaveSnapshot();
            }
            return prompt.LegalActions?.CastableCardIds.Contains(divination.InstanceId) == true ? LiveTable.Cast(divination) : null;
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(atEntry);
        Assert.NotNull(onStack);
        Assert.Equal(token, Assert.Single(exiled));

        using var entry = await Replay(atEntry);
        Assert.Equal(3, Assert.IsType<TriggeredAbility>(entry.LiveStack.Top).TriggeringCastManaSpent);
        using var stack = await Replay(onStack);
        var delayed = Assert.IsType<DelayedTriggeredAbility>(stack.LiveStack.Top);
        Assert.Equal(firing, delayed.Id);
        Assert.Equal(token, Assert.Single(delayed.About.Named).Ref);
        using var done = await Replay(live.SaveSnapshot());
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount, includeStackIdentity: true),
            StateFingerprint.Of(done.Seats, done.LiveStack, done.Triggers.PendingCount, includeStackIdentity: true));

        static LiveTable Position()
        {
            var game = LiveTable.Create(new Seat(Hand: ["Divination"],
                Battlefield: [Hellkite, "Island", "Island", "Island"]), new Seat());
            game.Seed = seed;
            game.KeepOpeningHands = true;
            return game;
        }

        static async Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!,
                () => Position().Facade).WaitAsync(HangGuard.Bound);
        }
    }
}
