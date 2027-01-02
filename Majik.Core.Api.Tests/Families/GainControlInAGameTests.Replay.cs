using System.Text.Json;
using System.Threading.Channels;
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

public sealed partial class GainControlInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveDuringTheBorrowRestoresTheSameControllerAndCleanup(int seats)
    {
        const int seed = 429;
        GameFacade Position()
        {
            var alice = new Seat(Hand: ["Act of Treason"], Battlefield: ["Mountain", "Mountain", "Mountain"]);
            var bob = new Seat(Battlefield: ["Hill Giant"]);
            return (seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new(), new())).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));

        var held = Assert.Single(live.Alice.Zones.Hand.CardsView, card => card.Name == "Act of Treason");
        var target = FindTarget(live);
        var prompt = await Next(prompts);
        while (target.Controller != live.Alice)
        {
            GameCommand command;
            if (prompt.LegalActions?.CastableCardIds.Contains(held.InstanceId) == true)
                command = LiveTable.Cast(held);
            else if (prompt.TargetsView is not null)
                command = new ChooseTargetsCommand([target.InstanceId]);
            else if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else
                command = SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }
        Assert.Same(live.Bob, target.Owner);
        Assert.True(target.HasEffectiveKeyword("Haste"));
        var before = Fingerprint(live);
        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var after = await Finish(live, target, prompts, prompt);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(save, Position,
            facade => facade.SubscribePrompts(next => restoredPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(restoredPrompts);
        while (restoredPrompts.Reader.TryRead(out var later)) restored = later;
        var restoredTarget = FindTarget(replay);
        Assert.Same(replay.Alice, restoredTarget.Controller);
        Assert.True(restoredTarget.HasEffectiveKeyword("Haste"));
        Assert.Equal(before, Fingerprint(replay));
        Assert.Equal(after, await Finish(replay, restoredTarget, restoredPrompts, restored));

        static Permanent FindTarget(GameFacade table) => table.Seats.SelectMany(
            player => player.Zones.Battlefield.CardsView).OfType<Permanent>().Single(card => card.Name == "Hill Giant");

        static string Fingerprint(GameFacade table) =>
            StateFingerprint.Of(table.Seats, table.LiveStack, table.Triggers.PendingCount, includeStackIdentity: true);

        static Task<PromptDto> Next(Channel<PromptDto> queue) =>
            queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade table, Channel<PromptDto> queue, PromptDto current, GameCommand command)
        {
            await table.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }

        static async Task<string> Finish(GameFacade table, Permanent creature, Channel<PromptDto> queue, PromptDto current)
        {
            while (creature.Controller != table.Bob)
                current = await Answer(table, queue, current, SnapshotReplayTests.NextCommand(table, current));
            Assert.False(creature.HasEffectiveKeyword("Haste"));
            Assert.Equal(ZoneType.Battlefield, creature.Zone);
            return Fingerprint(table);
        }
    }
}
