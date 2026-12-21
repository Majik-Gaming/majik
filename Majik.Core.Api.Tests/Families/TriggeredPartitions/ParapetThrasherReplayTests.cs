using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ParapetThrasherReplayTests
{
    private const int Seed = 6799;

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ReplayKeepsTheTargetAndTheNextFiringsUsedModeAndExcludedOpponent(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);
        var attack = await Next(prompts);
        while (!attack.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)))
            attack = await Answer(live, prompts, attack, SnapshotReplayTests.NextCommand(live, attack));
        var thrasher = Assert.Single(live.Alice.Zones.Battlefield.GetCards(), card => card.Name == "Parapet Thrasher");
        var dragon = Assert.Single(live.Alice.Zones.Battlefield.GetCards(), card => card.Name == "Shivan Dragon");
        var order = await Answer(live, prompts, attack, new DeclareAttackersCommand(
            [new(thrasher.InstanceId, live.Bob.Id), new(dragon.InstanceId, live.Seats[2].Id)]));
        while (order.TriggerOptions is null)
            order = await Answer(live, prompts, order, SnapshotReplayTests.NextCommand(live, order));
        var entries = order.TriggerOptions.Select(option => option.TriggerId).ToArray();
        Assert.Equal(2, entries.Length);
        var first = await Answer(live, prompts, order, new OrderTriggersCommand(entries));
        Assert.Equal(live.Alice.Id, first.PlayerId);
        var target = await Answer(live, prompts, first, new ChooseModeCommand(0));
        var ring = Assert.Single(target.Candidates!).InstanceId;
        var targetedSeat = Assert.Single(new[] { 1, 2 }, seat => live.Seats[seat].Zones.Battlefield.GetCards()
            .Any(card => card.Name == "Sol Ring" && card.InstanceId == ring));
        var sparedSeat = targetedSeat == 1 ? 2 : 1;
        var second = await Answer(live, prompts, target, new ChooseTargetsCommand([ring]));
        CheckHistory(second);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var priority = await Answer(live, prompts, second, new ChooseModeCommand(1));
        var firings = StackFirings(live);
        Assert.Equal(new[] { (entries[0], live.Seats[targetedSeat].Id, 0), (entries[1], live.Seats[sparedSeat].Id, 1) }, firings);
        var expected = await Resolve(live, prompts, priority, targetedSeat, sparedSeat);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(seats),
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(second.ModeOptions, restored.ModeOptions);
        CheckHistory(restored);
        var replayPriority = await Answer(replay, replayPrompts, restored, new ChooseModeCommand(1));
        Assert.Equal(firings, StackFirings(replay));
        Assert.Equal(expected, await Resolve(replay, replayPrompts, replayPriority, targetedSeat, sparedSeat));
    }

    private static GameFacade Position(int seats)
    {
        var alice = new Seat(Battlefield: ["Parapet Thrasher", "Shivan Dragon"]);
        var opponent = new Seat(Battlefield: ["Sol Ring"]);
        var game = (seats == 3 ? LiveTable.Create(alice, opponent, opponent)
            : LiveTable.Create(alice, opponent, opponent, opponent)).Facade;
        foreach (var card in game.Alice.Zones.Battlefield.GetCards().Cast<Permanent>())
            card.ClearSummoningSickness();
        return game;
    }

    private static (Guid Entry, Guid Recipient, int Choice)[] StackFirings(GameFacade game) =>
        game.LiveStack.GetAll().Cast<TriggeredAbility>().Zip(game.LiveStack.GetEntryIds(), (trigger, id) =>
            (id, trigger.TriggeringPlayer!.Id, Assert.Single(trigger.ModeOfEntry(id)!.Value.Choice))).ToArray();

    private static void CheckHistory(PromptDto offer)
    {
        var modes = Assert.IsAssignableFrom<IReadOnlyList<ModeOptionDto>>(offer.ModeOptions);
        Assert.False(modes[0].IsChoosable);
        Assert.Contains("chosen this turn", modes[0].UnavailableReason);
        Assert.True(modes[1].IsChoosable);
        Assert.True(modes[2].IsChoosable);
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto priority,
        int targetedSeat, int sparedSeat)
    {
        while (!game.LiveStack.IsEmpty)
            priority = await Answer(game, prompts, priority, new PassPriorityCommand());
        Assert.Contains(game.Seats[targetedSeat].Zones.Graveyard.GetCards(), card => card.Name == "Sol Ring");
        Assert.Contains(game.Seats[sparedSeat].Zones.Battlefield.GetCards(), card => card.Name == "Sol Ring");
        int[] expected = game.Seats.Count == 3 ? [20, 16, 15] : [20, 16, 15, 16];
        expected[targetedSeat] -= 4;
        Assert.Equal(expected, game.Seats.Select(seat => seat.LifeTotal));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
