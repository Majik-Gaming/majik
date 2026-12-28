using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Collection(FuzzCollection.Name)]
public sealed class SbaChoiceReplayTests
{
    private const string Legend = "Isamaru, Hound of Konda";
    private const string Commander = "Ragavan, Nimble Pilferer";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnOpenCommanderChoiceReplaysAfterTheActivePlayersLegendChoice(int seats)
    {
        using var live = Build(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watch = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var legend = await StartAtLegend(live, prompts.Reader);
        var keep = Legends(live).Last();
        await KeepLegend(live, legend, keep);
        var commander = await Next(prompts.Reader);
        AssertCommander(live, commander);
        Assert.Equal(2, Legends(live).Count());
        Assert.Single(live.Log.Actions, entry => entry.Command is ChoiceCommand);

        // A sandbox fork has its own decision flow over the copied board, including
        // the uncommitted legend choice. Save replay also restores the command history.
        var fork = SandboxGame.From(live.Seats, new GameRandom(583), _ =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            agent.QueueYesNo(true);
            return agent;
        }, liveStack: live.LiveStack, liveTurnState: live.Game.Services.TurnState);
        var forkChoices = new List<string>();
        fork.Game.Services.Decisions.Decided += entry =>
        {
            if (entry.Decision is DeclarativeChoice or YesNo)
                forkChoices.Add(entry.Decision.For.Name);
        };
        fork.Driver.SetPosition(fork.Game.Players[0], 1, StepStateType.PreCombatMain);
        using (fork.Driver.Open())
            await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(new[] { live.Alice.Name, live.Bob.Name }, forkChoices);
        Assert.Single(fork.Game.Players[0].Zones.Battlefield.CardsView, c => c.Name == Legend);
        Assert.Equal(2, Legends(live).Count());

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Build(seats),
            f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var replayLegend = await NextDecision(replayPrompts.Reader);
        Assert.Equal(replay.Alice.Id, replayLegend.PlayerId);
        var replayCommander = await NextDecision(replayPrompts.Reader);
        AssertCommander(replay, replayCommander);
        Assert.Equal(2, Legends(replay).Count());

        await TakeCommander(live);
        await TakeCommander(replay);
        Assert.Same(keep, Assert.Single(Legends(live)));
        var replayedKeep = Assert.Single(Legends(replay));
        Assert.Equal(keep.Timestamp, replayedKeep.Timestamp);
        Assert.Equal(keep.Ref.Incarnation, replayedKeep.Ref.Incarnation);
        Assert.Equal(Commander, Assert.Single(live.Bob.Zones.Command.CardsView).Name);
        Assert.Equal(Commander, Assert.Single(replay.Bob.Zones.Command.CardsView).Name);
        Assert.Equal(live.Alice.Zones.Graveyard.CardsView.Select(c => c.Name),
            replay.Alice.Zones.Graveyard.CardsView.Select(c => c.Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASeparateConcessionReusesOnlyAnUnchangedLegendOffer(bool changesOffer)
    {
        using var game = Build(4, changesOffer, loseSeat: true);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watch = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var legend = await StartAtLegend(game, prompts.Reader);
        var keep = changesOffer ? Legends(game).Single(c => c.Owner == game.Seats[2]) : Legends(game).First();
        await KeepLegend(game, legend, keep);
        AssertCommander(game, await Next(prompts.Reader));

        // Dave loses in the check, while Carol concedes out of the pending choice.
        await game.ConcedeAsync(game.Seats[2].Id).WaitAsync(HangGuard.Bound);
        var refreshed = await Next(prompts.Reader);
        if (changesOffer)
        {
            Assert.Equal(game.Alice.Id, refreshed.PlayerId);
            Assert.DoesNotContain(refreshed.Candidates!, card => card.InstanceId == keep.InstanceId);
            keep = Legends(game).First();
            await KeepLegend(game, refreshed, keep);
            refreshed = await Next(prompts.Reader);
        }
        AssertCommander(game, refreshed);
        await TakeCommander(game);

        Assert.Same(keep, Assert.Single(Legends(game)));
        Assert.Collection(game.Game.Departures,
            d =>
            {
                Assert.Same(game.Seats[2], d.Player);
                Assert.Equal(LeaveReason.Conceded, d.Reason);
                Assert.Equal(1, d.Order);
            },
            d =>
            {
                Assert.Same(game.Seats[3], d.Player);
                Assert.Equal(LeaveReason.Lost, d.Reason);
                Assert.Equal(2, d.Order);
            });
    }

    [Fact]
    public async Task AConcessionAtTwoSeatsEndsTheGameWithTheChoiceUncommitted()
    {
        using var game = Build(2);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watch = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await StartAtLegend(game, prompts.Reader);

        await game.ConcedeAsync(game.Bob.Id).WaitAsync(HangGuard.Bound);

        Assert.Same(game.Alice, game.Standing.Winner);
        Assert.Equal(2, Legends(game).Count());
        Assert.Single(game.Bob.Zones.Exile.CardsView);
        Assert.DoesNotContain(game.Log.Actions, entry => entry.Command is ChoiceCommand or ChooseYesNoCommand);
    }

    private static GameFacade Build(int seats, bool extraLegend = false, bool loseSeat = false)
    {
        var facade = GameFacade.Create(CommanderGameThroughTheFacadeTests.Table(seats));
        using var scope = facade.Game.EnterScope();
        facade.Game.Services.Zones.MoveCard(facade.Bob.Zones.Command.CardsView.Single(), ZoneType.Command, ZoneType.Exile);
        for (var i = 0; i < 2; i++)
            facade.Place(facade.Alice, facade.Game.CreateCard(facade.Alice, Legend), ZoneType.Battlefield);
        if (extraLegend)
        {
            var owner = facade.Seats[2];
            var borrowed = (Permanent)facade.Place(owner, facade.Game.CreateCard(owner, Legend), ZoneType.Battlefield);
            facade.Game.Services.Effects.Register(ControlEffects.Gain(borrowed, facade.Alice));
        }
        if (loseSeat) Fx.LoseLife(facade.Seats[3], facade.Seats[3].LifeTotal);
        return facade;
    }

    private static IEnumerable<Card> Legends(GameFacade game) =>
        game.Seats.SelectMany(p => p.Zones.Battlefield.CardsView).OfType<Card>()
            .Where(c => c.Controller == game.Alice && c.Name == Legend);

    private static async Task<PromptDto> StartAtLegend(GameFacade game, ChannelReader<PromptDto> prompts)
    {
        await game.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(583)).WaitAsync(HangGuard.Bound);
        while (true)
        {
            var next = await Next(prompts);
            if (!next.ExpectedKinds.Contains(nameof(MulliganCommand)))
            {
                Assert.Equal(game.Alice.Id, next.PlayerId);
                Assert.Equal("PickOne", next.ChoiceView?.Kind);
                return next;
            }
            await game.SubmitAsync(new MulliganCommand(true) { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        }
    }

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> NextDecision(ChannelReader<PromptDto> prompts)
    {
        while (true)
        {
            var next = await Next(prompts);
            if (next.ChoiceView is not null || next.YesNoView is not null) return next;
        }
    }

    private static void AssertCommander(GameFacade game, PromptDto prompt)
    {
        Assert.Equal(game.Bob.Id, prompt.PlayerId);
        Assert.Equal(Commander, prompt.YesNoView?.SourceCardName);
        Assert.Equal(ZoneType.Exile, Assert.Single(game.Bob.Zones.Exile.CardsView).Zone);
    }

    private static Task KeepLegend(GameFacade game, PromptDto prompt, Card keep) =>
        game.SubmitAsync(new ChoiceCommand(prompt.ChoiceView!.Kind, [keep.InstanceId])
            { PlayerId = game.Alice.Id }).WaitAsync(HangGuard.Bound);

    private static Task TakeCommander(GameFacade game) =>
        game.SubmitAsync(new ChooseYesNoCommand(true) { PlayerId = game.Bob.Id }).WaitAsync(HangGuard.Bound);
}
