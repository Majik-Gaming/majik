using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class KeigaDeathControlInAGameTests
{
    [Fact]
    public async Task ReplayRestoresTheDeathsUnansweredAndAnnouncedTarget()
    {
        const int seed = 97;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Murder"], Battlefield: ["Swamp", "Swamp", "Swamp", "Hill Giant", "Grizzly Bears"]),
            new Seat(Battlefield: [Keiga])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var murder = Find(live, "Murder", ZoneType.Hand);
        var source = Find(live, Keiga, ZoneType.Battlefield);
        var target = Find(live, "Hill Giant", ZoneType.Battlefield);
        var prompt = await Next(prompts);
        while (prompt.TargetsView is null)
        {
            var action = prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.CastableCardIds.Contains(murder.InstanceId) == true
                ? LiveTable.Cast(murder) : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, action);
        }
        Assert.Equal(live.Alice.Id, prompt.PlayerId);
        prompt = await Answer(live, prompts, prompt, new ChooseTargetsCommand([source.InstanceId]));
        while (prompt.TargetsView is null)
        {
            var action = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? (GameCommand)new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, action);
        }

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        Assert.Equal(1, prompt.TargetsView.MinTargets);
        Assert.Equal(1, prompt.TargetsView.MaxTargets);
        var waiting = Save(live);
        prompt = await Answer(live, prompts, prompt, new ChooseTargetsCommand([target.InstanceId]));
        Assert.Same(target, Assert.Single(Assert.IsType<TriggeredAbility>(live.LiveStack.Top).ChosenTargets[0]));
        var stacked = Save(live);
        var expected = await Resolve(live, prompts, prompt);

        foreach (var (snapshot, awaitingTarget) in new[] { (waiting, true), (stacked, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            if (awaitingTarget)
            {
                Assert.Equal(replay.Bob.Id, restored.PlayerId);
                restored = await Answer(replay, replayPrompts, restored,
                    new ChooseTargetsCommand([Find(replay, "Hill Giant", ZoneType.Battlefield).InstanceId]));
            }
            Assert.Equal(expected, await Resolve(replay, replayPrompts, restored));
        }
    }

    private static ICard Find(GameFacade game, string name, ZoneType zone) => game.Seats
        .SelectMany(player => zone == ZoneType.Hand ? player.Zones.Hand.CardsView : player.Zones.Battlefield.CardsView)
        .Single(card => card.Name == name);

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt,
        GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        var target = Find(game, "Hill Giant", ZoneType.Battlefield);
        Assert.Same(game.Bob, target.Controller);
        Assert.Same(game.Alice, target.Owner);
        Assert.Same(game.Alice, Find(game, "Grizzly Bears", ZoneType.Battlefield).Controller);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
