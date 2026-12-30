using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class AttachedAttackReplayTests
{
    private const int Seed = 350947785;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DrakusethReplaysTheOptionalTargetsWithoutChangingThePrimaryTarget(int seats)
    {
        const string dragon = "Drakuseth, Maw of Flames";
        GameFacade Start()
        {
            var caster = new Seat(Battlefield: [dragon]);
            var recipient = new Seat(Battlefield: ["Wall of Stone"]);
            return (seats == 4 ? LiveTable.Create(caster, recipient, new Seat(), new Seat()) : LiveTable.Create(caster, recipient)).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Start();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var attacker = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == dragon);
        var wallId = live.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == "Wall of Stone").InstanceId;
        var first = await Next(prompts);
        while (first.TargetsView is null)
        {
            var command = first.AttackOptions is not null
                ? new DeclareAttackersCommand([new(attacker.InstanceId, live.Bob.Id)])
                : SnapshotReplayTests.NextCommand(live, first);
            var next = Answer(live, prompts, first, command);
            Assert.Same(next, await Task.WhenAny(next, live.FullGameTask!));
            first = await next;
        }
        Assert.Contains(first.PlayerCandidates!, candidate => candidate.Id == live.Bob.Id);
        var pending = await Answer(live, prompts, first, new ChooseTargetsCommand([live.Bob.Id]));
        Assert.Equal(0, pending.TargetsView!.MinTargets);
        Assert.Equal(2, pending.TargetsView.MaxTargets);
        Assert.DoesNotContain(pending.PlayerCandidates ?? [], candidate => candidate.Id == live.Bob.Id);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, pending);

        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(saved, Start,
            game => game.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(pending.PlayerId, restored.PlayerId);
        Assert.Equal((pending.Candidates ?? []).Select(card => card.InstanceId),
            (restored.Candidates ?? []).Select(card => card.InstanceId));
        Assert.Equal(expected, await Finish(replay, repeated, restored));

        async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto choice)
        {
            var hits = new List<DamageDealtEvent>();
            game.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
            var priority = await Answer(game, queue, choice, new ChooseTargetsCommand([wallId]));
            while (game.LiveStack.Count > 0) priority = await Answer(game, queue, priority, new PassPriorityCommand());
            Assert.Equal([(game.Bob.Id, 4), (wallId, 3)], hits.Select(hit => (hit.TargetInstanceId, hit.Amount)));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    // CR 508.3a, 603.3d: both the outstanding choice and the chosen target survive a save and replay.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePendingAndStackedTargetPromptReplay(bool stacked)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var host = live.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Grizzly Bears");
        var targetId = live.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == "Forest").InstanceId;

        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var pending = await Next(prompts);
        while (!pending.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
        {
            var command = pending.AttackOptions is not null
                ? new DeclareAttackersCommand([new(host.InstanceId, live.Bob.Id)])
                : SnapshotReplayTests.NextCommand(live, pending);
            pending = await Answer(live, prompts, pending, command);
        }

        Assert.Equal(live.Alice.Id, pending.PlayerId);
        Assert.Contains(pending.Candidates!, card => card.InstanceId == targetId);
        if (stacked) pending = await Answer(live, prompts, pending, new ChooseTargetsCommand([targetId]));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(pending.PlayerId, restored.PlayerId);
        Assert.Equal(pending.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal((pending.Candidates ?? []).Select(card => card.InstanceId),
            (restored.Candidates ?? []).Select(card => card.InstanceId));

        Assert.Equal(await Finish(live, prompts, pending), await Finish(replay, repeated, restored));

        async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto prompt)
        {
            if (!stacked) prompt = await Answer(game, queue, prompt, new ChooseTargetsCommand([targetId]));
            var trigger = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
            Assert.Same(game.Alice, trigger.Controller);
            Assert.Same(game.Bob, trigger.TriggeringAttack?.DefendingPlayer);
            var target = Assert.IsAssignableFrom<ICard>(Assert.Single(Assert.Single(trigger.ChosenTargets)));
            Assert.Equal(targetId, target.InstanceId);
            while (game.LiveStack.Count > 0) prompt = await Answer(game, queue, prompt, new PassPriorityCommand());
            Assert.Equal(ZoneType.Graveyard, target.Zone);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static GameFacade Position()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Argentum Armor", "Grizzly Bears"]),
            new Seat(Battlefield: ["Forest"]), new Seat(), new Seat());
        var armor = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Argentum Armor");
        armor.AttachTo((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Grizzly Bears"));
        return table.Facade;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
