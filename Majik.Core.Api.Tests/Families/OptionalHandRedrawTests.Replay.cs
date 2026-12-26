using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalHandRedrawTests
{
    private const int Seed = 352995445;
    private const string Fixture = "Optional hand redraw fixture";

    [Fact]
    public async Task ACheckpointAtTheSecondAnswerReplaysAndCanBranchIndependently()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var flow = Channel.CreateUnbounded<PromptDto>();
        using var prompts = live.SubscribePrompts(p => flow.Writer.TryWrite(p));
        var trace = Trace(live);
        var first = await Start(live, flow);
        var second = await Answer(live, flow, first, new ChooseYesNoCommand(true));

        second.PlayerId.Should().Be(live.Bob.Id);
        second.YesNoView!.Question.Should().Contain("Discard your entire hand to draw 5 cards?").And.Contain("Alice accepted.")
            .And.NotContain("Lightning Bolt");
        trace.Should().BeEmpty();
        var during = Fingerprint(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var original = await Finish(live, flow, second, acceptSecond: false);
        await CheckRestored(acceptSecond: false);
        await CheckRestored(acceptSecond: true);
        Fingerprint(live).Should().Be(original);

        async Task CheckRestored(bool acceptSecond)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var replayFlow = Channel.CreateUnbounded<PromptDto>();
            List<string>? replayTrace = null;
            using var replay = await GameFacade.FromSnapshot(saved, Position, facade =>
            {
                replayTrace = Trace(facade);
                facade.SubscribePrompts(p => replayFlow.Writer.TryWrite(p));
            }).WaitAsync(HangGuard.Bound);
            var pending = await Next(replayFlow);
            while (replayFlow.Reader.TryRead(out var later)) pending = later;
            pending.YesNoView.Should().Be(second.YesNoView);
            pending.PlayerId.Should().Be(second.PlayerId);
            Fingerprint(replay).Should().Be(during);
            replayTrace.Should().BeEmpty();
            var result = await Finish(replay, replayFlow, pending, acceptSecond);
            if (acceptSecond)
            {
                result.Should().NotBe(original);
                replay.Bob.Zones.Hand.Count.Should().Be(5);
            }
            else
            {
                result.Should().Be(original);
                replayTrace.Should().Equal(trace);
            }
        }
    }

    [Fact]
    public async Task ASeatThatAlreadyAcceptedCanLeaveWhileAnotherSeatDecides()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var game = Position();
        var flow = Channel.CreateUnbounded<PromptDto>();
        using var prompts = game.SubscribePrompts(p => flow.Writer.TryWrite(p));
        var trace = Trace(game);
        var alice = await Start(game, flow);
        var bob = await Answer(game, flow, alice, new ChooseYesNoCommand(true));
        var carol = await Answer(game, flow, bob, new ChooseYesNoCommand(true));
        carol.PlayerId.Should().Be(game.Seats[2].Id);
        await game.ConcedeAsync(game.Bob.Id).WaitAsync(HangGuard.Bound);

        var renewed = await Next(flow);
        renewed.PlayerId.Should().Be(carol.PlayerId);
        renewed.YesNoView!.Question.Should().Contain("Alice accepted.").And.NotContain("Bob accepted.");
        var dan = await Answer(game, flow, renewed, new ChooseYesNoCommand(true));
        dan.YesNoView!.Question.Should().Contain("Carol accepted.").And.NotContain("Bob accepted.");
        await Answer(game, flow, dan, new ChooseYesNoCommand(false));

        game.Bob.HasLost.Should().BeTrue();
        game.Alice.Zones.Hand.Count.Should().Be(5);
        game.Seats[2].Zones.Hand.Count.Should().Be(5);
        trace.Should().NotContain(e => e.StartsWith("Bob/", StringComparison.Ordinal));
    }

    // CR 121.2b, 800.4a: the draw limit leaves with its controller, so the seats it stopped are asked after all.
    [Fact]
    public async Task ADrawLimitThatLeavesWithItsControllerLetsTheOthersChoose()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var game = Position(bob: new Seat(Battlefield: ["Narset, Parter of Veils"]));
        var flow = Channel.CreateUnbounded<PromptDto>();
        using var prompts = game.SubscribePrompts(p => flow.Writer.TryWrite(p));
        var bob = await Start(game, flow, firstAsked: game.Bob.Id);
        await game.ConcedeAsync(game.Bob.Id).WaitAsync(HangGuard.Bound);

        var alice = await Next(flow);
        alice.PlayerId.Should().Be(game.Alice.Id);
        alice.YesNoView.Should().NotBeNull();
        var carol = await Answer(game, flow, alice, new ChooseYesNoCommand(true));
        carol.PlayerId.Should().Be(game.Seats[2].Id);
        var dan = await Answer(game, flow, carol, new ChooseYesNoCommand(true));
        await Answer(game, flow, dan, new ChooseYesNoCommand(false));

        bob.PlayerId.Should().NotBe(alice.PlayerId);
        game.Alice.Zones.Hand.Count.Should().Be(5);
        game.Seats[2].Zones.Hand.Count.Should().Be(5);
    }

    // CR 800.4a: the spell leaves with its caster while another seat decides; the table plays on.
    [Fact]
    public async Task TheCasterCanLeaveWhileAnotherSeatDecides()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var game = Position();
        var flow = Channel.CreateUnbounded<PromptDto>();
        using var prompts = game.SubscribePrompts(p => flow.Writer.TryWrite(p));
        var bob = await Answer(game, flow, await Start(game, flow), new ChooseYesNoCommand(true));
        bob.PlayerId.Should().Be(game.Bob.Id);
        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);

        var next = await Next(flow);
        for (var i = 0; next.YesNoView?.SourceCardName == Fixture && i < 4; i++)
        {
            next.YesNoView.Question.Should().NotContain("Alice accepted.");
            next = await Answer(game, flow, next, new ChooseYesNoCommand(false));
        }

        next.PlayerId.Should().NotBe(game.Alice.Id);
        game.Alice.HasLost.Should().BeTrue();
        game.LiveStack.CurrentlyResolving.Should().BeNull();
    }

    private static GameFacade Position() => Position(new Seat());

    private static GameFacade Position(Seat bob)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Lightning Bolt"]), bob, new Seat(), new Seat());
        table.KeepOpeningHands = true;
        table.StartInHand(table.Alice, DefinitionBuild.Build(WheelDefinition(), table.Alice));
        return table.Facade;
    }

    private static async Task<PromptDto> Start(GameFacade game, Channel<PromptDto> flow, Guid? firstAsked = null)
    {
        var card = game.Alice.Zones.Hand.CardsView.Single(c => c.Name == Fixture);
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(flow);
        for (var i = 0; prompt.YesNoView?.SourceCardName != Fixture && i < 48; i++)
        {
            var canCast = prompt.PlayerId == game.Alice.Id && game.CurrentPhase == StepStateType.PreCombatMain
                && card.Zone == ZoneType.Hand && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand));
            var command = canCast ? LiveTable.Cast(card) : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, flow, prompt, command);
        }

        prompt.YesNoView!.SourceCardName.Should().Be(Fixture);
        prompt.PlayerId.Should().Be(firstAsked ?? game.Alice.Id);
        return prompt;
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> flow, PromptDto pending, bool acceptSecond)
    {
        var carol = await Answer(game, flow, pending, new ChooseYesNoCommand(acceptSecond));
        carol.PlayerId.Should().Be(game.Seats[2].Id);
        var dan = await Answer(game, flow, carol, new ChooseYesNoCommand(false));
        dan.PlayerId.Should().Be(game.Seats[3].Id);
        var complete = await Answer(game, flow, dan, new ChooseYesNoCommand(false));
        complete.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
        return Fingerprint(game);
    }

    private static List<string> Trace(GameFacade game)
    {
        var trace = new List<string>();
        game.EventBus.Subscribe<DiscardedEvent>(e => trace.Add($"{e.Player.Name}/discard/{e.Card.InstanceId}"));
        game.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (game.LiveStack.CurrentlyResolving is not null) trace.Add($"{e.Player.Name}/draw/{e.Card.InstanceId}");
        });
        return trace;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static Task<PromptDto> Next(Channel<PromptDto> flow) =>
        flow.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> flow, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(flow);
    }
}
