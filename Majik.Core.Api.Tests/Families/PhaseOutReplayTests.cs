using System.Text.Json;
using System.Threading.Channels;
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
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class PhaseOutReplayTests
{
    private const string Defiant = "U.S.S. Defiant, Mirror Migrant";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReplayingAWaitForTargetsKeepsTheOfferAndTheResolvedPhasingBatch(int seats)
    {
        const int seed = 301;
        using var cancellation = new CancellationTokenSource();
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var ship = (Permanent)original.Alice.Zones.Hand.CardsView.Single(card => card.Name == Defiant);
        var creature = (Permanent)original.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Grizzly Bears");
        await original.StartFullGameAsync(firstPlayerSlot: 1, maxTurns: seats + 1,
            rng: new GameRandom(seed), ct: cancellation.Token).WaitAsync(HangGuard.Bound);

        var offer = await Next(prompts.Reader);
        while (offer.TargetsView is null)
        {
            var action = offer.PlayerId == original.Alice.Id && original.GetState().Phase == nameof(StepStateType.End)
                && offer.ExpectedKinds.Contains(nameof(CastSpellCommand)) && original.Alice.Zones.Hand.CardsView.Contains(ship)
                ? new CastSpellCommand(ship.InstanceId, [], null, null)
                : Pass(original, offer);
            await Submit(original, offer, action);
            offer = await Next(prompts.Reader);
        }

        Assert.Equal((0, 1), (offer.TargetsView.MinTargets, offer.TargetsView.MaxTargets));
        Assert.Equal(creature.InstanceId, Assert.Single(offer.Candidates!).InstanceId);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), ct: cancellation.Token)
            .WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(JsonSerializer.Serialize(offer.TargetsView), JsonSerializer.Serialize(restored.TargetsView));
        Assert.Equal(JsonSerializer.Serialize(offer.Candidates), JsonSerializer.Serialize(restored.Candidates));

        var fork = SandboxGame.From(original.Game.Players, new GameRandom(seed),
            _ => new ScriptedAgent { PlainAnswers = true },
            original.Services.Stack, original.Services.TurnState, original.Services.Cards);
        Assert.Contains(fork.State.OccurrenceIssues, issue => issue.Location == TriggerOccurrenceLocation.Announcing);
        Assert.False(fork.State.IsComplete);
        Assert.True(ship.IsPresentOnBattlefield);
        Assert.True(creature.IsPresentOnBattlefield);

        var expected = await ResolveChoice(original, offer, prompts.Reader, creature.InstanceId, forkOnStack: true);
        var actual = await ResolveChoice(replay, restored, replayPrompts.Reader, creature.InstanceId);
        Assert.Equal(expected.Fingerprint, actual.Fingerprint);
        Assert.Equal(expected.Members, actual.Members);
        await cancellation.CancelAsync();

        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var alice = new Seat(Hand: [Defiant], Battlefield: ["Forest", "Forest", "Grizzly Bears"]);
            var other = new Seat();
            return (seats == 2 ? LiveTable.Create(alice, other) : LiveTable.Create(alice, other, other, other)).Facade;
        }
    }

    private static async Task<(string Fingerprint, Guid[] Members)> ResolveChoice(GameFacade facade, PromptDto offer,
        ChannelReader<PromptDto> prompts, Guid target, bool forkOnStack = false)
    {
        var batches = new List<Guid[]>();
        using var sub = facade.Subscribe(evt =>
        {
            if (evt.Type == nameof(PermanentPhasedOutEvent))
                batches.Add(evt.Payload.GetProperty("permanentIds").EnumerateArray().Select(id => id.GetGuid()).ToArray());
        });
        await Submit(facade, offer, new ChooseTargetsCommand([target]));
        var next = await Next(prompts);
        if (forkOnStack)
        {
            var fork = SandboxGame.From(facade.Game.Players, new GameRandom(301),
                _ => new ScriptedAgent { PlainAnswers = true }, facade.Services.Stack,
                facade.Services.TurnState, facade.Services.Cards);
            Assert.True(fork.State.IsComplete);
            var copiedCreature = Assert.IsAssignableFrom<Permanent>(fork.State.CardMap[target]);
            var copiedShip = Assert.Single(fork.Game.Players[0].Zones.Battlefield.CardsView.OfType<Permanent>(),
                card => card.Name == Defiant);
            using (fork.Driver.Open())
            {
                fork.Game.Services.Effects.Register(ControlEffects.Gain(copiedCreature, fork.Game.Players[1]));
                await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
            }
            Assert.True(copiedShip.IsPresentOnBattlefield);
            Assert.True(copiedCreature.IsPresentOnBattlefield);
            Assert.Same(facade.Alice, facade.Alice.Zones.Battlefield.CardsView.Single(card => card.InstanceId == target).Controller);
        }
        while (facade.GetState().Players[0].PhasedOut is not { Count: 2 })
        {
            await Submit(facade, next, Pass(facade, next));
            next = await Next(prompts);
        }
        var members = Assert.Single(batches);
        Assert.Contains(target, members);
        return (StateFingerprint.Of(facade.Game.Players, facade.Services.Stack, facade.Services.Triggers.PendingCount), members);
    }

    private static GameCommand Pass(GameFacade facade, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            : SnapshotReplayTests.NextCommand(facade, prompt);

    private static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
        facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
