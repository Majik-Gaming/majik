using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PutCountersOnTargetProofTests
{
    // CR 603.3d, 608.2b: copying a stacked frame keeps the two targets already chosen.
    // The copy still checks "you control" when each of those objects is affected.
    [Theory]
    [InlineData("choosing")]
    [InlineData("stacked")]
    [InlineData("resolved")]
    public async Task FilteredEntryTriggerReplaysAndItsForkRechecksTheHeldTargets(string checkpoint)
    {
        const int seed = 6120;
        const string sourceName = "Basri's Acolyte";
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [sourceName], Battlefield: ["Plains", "Plains", "Plains", "Plains", "Grizzly Bears", "Hill Giant"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var source = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == sourceName);
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            GameSnapshot? snapshot = null;
            var prompt = await Read(prompts.Reader);
            while (live.LiveStack.Top is not ITriggeredAbility)
            {
                GameCommand command;
                if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                {
                    CheckAnnouncing(live, prompt);
                    if (checkpoint == "choosing") snapshot = live.SaveSnapshot();
                    command = Choose(live);
                }
                else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                    command = new ChooseManaCommand([]);
                else if (prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(source.InstanceId) == true)
                    command = LiveTable.Cast(source);
                else
                    command = SnapshotReplayTests.NextCommand(live, prompt);
                prompt = await Answer(live, prompts.Reader, prompt, command);
            }

            await CheckStackedFork(live);
            if (checkpoint == "stacked") snapshot = live.SaveSnapshot();
            var actual = await Finish(live, prompts.Reader, prompt);
            if (checkpoint == "resolved") snapshot = live.SaveSnapshot();
            snapshot.Should().NotBeNull();
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(snapshot))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);
            var replayPrompt = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) replayPrompt = later;
            if (checkpoint == "choosing")
            {
                CheckAnnouncing(replay, replayPrompt);
                replayPrompt = await Answer(replay, replayPrompts.Reader, replayPrompt, Choose(replay));
            }
            if (checkpoint == "resolved") replay.LiveStack.Count.Should().Be(0);
            else await CheckStackedFork(replay);
            (await Finish(replay, replayPrompts.Reader, replayPrompt)).Should().Be(actual);
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Creature[] Targets(GameFacade facade)
        {
            var board = facade.Alice.Zones.Battlefield.GetCards().OfType<Creature>().ToArray();
            return [board.Single(c => c.Name == "Grizzly Bears"), board.Single(c => c.Name == "Hill Giant")];
        }

        static ChooseTargetsCommand Choose(GameFacade facade) => new(Targets(facade).Select(c => c.InstanceId).ToArray());

        static SandboxGame Fork(GameFacade facade) =>
            SandboxGame.From(facade.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: facade.LiveStack);

        static void CheckAnnouncing(GameFacade facade, PromptDto prompt)
        {
            prompt.ExpectedKinds.Should().Contain(nameof(ChooseTargetsCommand));
            prompt.Candidates!.Select(candidate => candidate.InstanceId)
                .Should().BeEquivalentTo(Targets(facade).Select(target => target.InstanceId));
            (prompt.TargetsView!.MinTargets, prompt.TargetsView.MaxTargets).Should().Be((0, 2));
            var choosing = Fork(facade);
            var issue = choosing.State.OccurrenceIssues.Should().ContainSingle().Which;
            (issue.Location, issue.Reasons).Should().Be(
                (TriggerOccurrenceLocation.Announcing, StackCopyReason.SuspendedOperation));
            Assert.Throws<IncompleteStackCopyException>(() => choosing.Driver);
            Targets(facade).Should().OnlyContain(target => Count(target) == 0);
        }

        static async Task CheckStackedFork(GameFacade facade)
        {
            var original = Assert.IsType<TriggeredAbility>(facade.LiveStack.Top);
            var targets = Targets(facade);
            original.ChosenTargets.Should().ContainSingle().Which.Should().Equal(targets);
            var pending = Fork(facade);
            pending.State.IsComplete.Should().BeTrue();
            pending.Game.Services.Stack.GetEntryIds().Should().Equal(facade.LiveStack.GetEntryIds());
            var carried = Assert.IsType<TriggeredAbility>(pending.Game.Services.Stack.Top);
            carried.Id.Should().Be(original.Id);
            var copies = targets.Select(target => (Creature)pending.State.CardMap[target.InstanceId]).ToArray();
            var held = carried.HeldTargetsForChange.Slots.Single();
            held.Select(target => target.Chosen).Should().Equal(copies);
            held.Select(target => target.Object).Should().Equal(targets.Select(target => (ObjectRef?)target.Ref));
            for (var i = 0; i < targets.Length; i++) copies[i].Should().NotBeSameAs(targets[i]);
            copies.Should().OnlyContain(target => Count(target) == 0);
            using (pending.Driver.Open())
            {
                var opponent = pending.State.PlayerMap[facade.Bob];
                pending.Game.Services.Effects.Register(ControlEffects.Gain(copies[0], opponent));
                await pending.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
                copies[0].Controller.Should().BeSameAs(opponent);
                Count(copies[0]).Should().Be(0);
                Count(copies[1]).Should().Be(1);
            }
            pending.Game.Services.Stack.Count.Should().Be(0);
            targets.Should().OnlyContain(target => target.Controller == facade.Alice && Count(target) == 0);
            facade.LiveStack.Top.Should().BeSameAs(original);
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Read(reader);
        }

        static async Task<string> Finish(GameFacade facade, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (facade.LiveStack.Count != 0)
                prompt = await Answer(facade, reader, prompt, new PassPriorityCommand());
            var targets = Targets(facade);
            targets.Should().OnlyContain(target => Count(target) == 1);
            var copy = Fork(facade);
            copy.State.IsComplete.Should().BeTrue();
            var copies = targets.Select(target => (Creature)copy.State.CardMap[target.InstanceId]).ToArray();
            for (var i = 0; i < targets.Length; i++) copies[i].Should().NotBeSameAs(targets[i]);
            copies.Should().OnlyContain(target => Count(target) == 1);
            using (copy.Driver.Open()) await copy.Driver.RunTurnAsync(copy.State.Players[1], 2);
            copies.Should().OnlyContain(target => Count(target) == 1);
            targets.Should().OnlyContain(target => Count(target) == 1);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        }
    }
}
