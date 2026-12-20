using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CuriousAltisaurReplayTests
{
    private const int Seed = 348817718;
    private const string Altisaur = CuriousAltisaurInAGameTests.Altisaur;

    [Fact]
    public async Task ACombatHitOnTheStackReplaysTheExactDealerAndDraw()
    {
        static GameFacade Table() => LiveTable.Create(new Seat(Battlefield: [Altisaur]), new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(Seed));

        var dinosaur = Assert.Single(live.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.Name == Altisaur);
        var offer = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.AttackOptions?.Any(option => option.AttackerId == dinosaur.InstanceId) == true
                ? new DeclareAttackersCommand([new(dinosaur.InstanceId, live.Seats[2].Id)])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }
        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(dinosaur.Ref, firing.TriggeringObject!.Object);
        Assert.Equal(dinosaur.Ref, firing.SourceObject);
        Assert.Equal(18, live.Seats[2].LifeTotal);
        var before = live.Alice.Zones.Hand.Count;
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        var restoredFiring = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal((firing.Id, firing.SourceObject, firing.TriggeringObject.Object, firing.Controller.Id),
            (restoredFiring.Id, restoredFiring.SourceObject, restoredFiring.TriggeringObject!.Object, restoredFiring.Controller.Id));
        Assert.Equal(await Finish(live, prompts, offer), await Finish(replay, replayPrompts, restored));

        async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            while (!facade.LiveStack.IsEmpty)
                prompt = await Answer(facade, queue, prompt, new PassPriorityCommand());
            Assert.Equal(before + 1, facade.Alice.Zones.Hand.Count);
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts,
        PromptDto offer, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
