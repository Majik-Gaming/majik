using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CountedTargetCapInAGameTests
{
    [Fact]
    [SecondEffectCase]
    public async Task AThirdTargetIsRefusedAndTheAcceptedTargetsReplayAfterADefenderLeaves()
    {
        using var live = ReplayTable();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(4)).WaitAsync(HangGuard.Bound);
        var creatures = Bears(live);
        var offer = await Next(prompts.Reader);
        while (offer.TargetsView is null)
        {
            var action = offer.AttackOptions is null ? SnapshotReplayTests.NextCommand(live, offer)
                : new DeclareAttackersCommand(
                    [new(creatures[0].InstanceId, live.Bob.Id), new(creatures[1].InstanceId, live.Seats[2].Id)]);
            await Answer(live, offer, action);
            offer = await Next(prompts.Reader);
        }

        await live.ConcedeAsync(live.Seats[2].Id).WaitAsync(HangGuard.Bound);
        offer = await Next(prompts.Reader);
        Assert.Equal((0, 2), (offer.TargetsView!.MinTargets, offer.TargetsView.MaxTargets));
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Answer(live, offer, new ChooseTargetsCommand(creatures.Select(creature => creature.InstanceId).ToArray())));
        Assert.Contains("3 targets", error.Message);
        await Answer(live, offer, new ChooseTargetsCommand([creatures[0].InstanceId, creatures[1].InstanceId]));
        var priority = await Next(prompts.Reader);
        CheckStack(live);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, ReplayTable,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var replayOffer = await Next(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var newer)) replayOffer = newer;
        Assert.True(replay.Seats[2].HasLost);
        CheckStack(replay);

        await Finish(live, priority, prompts.Reader);
        await Finish(replay, replayOffer, replayPrompts.Reader);
        Assert.Equal(new[] { 2, 2, 0 }, Bears(live).Select(Counters));
        Assert.Equal(Bears(live).Select(Counters), Bears(replay).Select(Counters));
    }

    private static GameFacade ReplayTable()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6489));
        return LiveTable.Create(new Seat(Battlefield: [Martok, "Vorinclex, Monstrous Raider", "Grizzly Bears", "Grizzly Bears", "Grizzly Bears"]),
            new Seat(), new Seat(), new Seat()).Facade;
    }

    private static Permanent[] Bears(GameFacade table) =>
        table.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.Name == "Grizzly Bears").ToArray();

    private static void CheckStack(GameFacade table)
    {
        var ability = Assert.IsType<TriggeredAbility>(table.LiveStack.Top);
        Assert.Equal(2, Assert.Single(ability.EffectiveTargetRequests)!.MaxTargets);
        Assert.Equal(Bears(table).Take(2).Cast<object>(), Assert.Single(ability.ChosenTargets));
    }

    private static async Task Finish(GameFacade game, PromptDto offer, ChannelReader<PromptDto> prompts)
    {
        while (game.CurrentPhase == StepStateType.DeclareAttackers)
        {
            await Answer(game, offer, new PassPriorityCommand());
            offer = await Next(prompts);
        }
    }

    private static Task Answer(GameFacade facade, PromptDto prompt, GameCommand command) =>
        facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static Task<PromptDto> Next(ChannelReader<PromptDto> reader) =>
        reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
