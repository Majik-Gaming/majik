using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CountedTokenBatchReplayTests
{
    private const int Seed = 661;

    [Fact]
    public async Task ACountedBatchCanReplayBothReplacementOrdersOrLoseItsController()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Position();
        using var live = table.Facade;
        var originalEntries = Entries(live);
        var spell = table.In(table.Alice, ZoneType.Hand, "Gather the White Lotus");
        GameSnapshot? snapshot = null;
        PromptDto? choice = null;
        string? originalFingerprint = null;
        table.Observe = prompt =>
        {
            if (snapshot is null && prompt.ExpectedKinds.Contains(nameof(ChooseModeCommand)))
            {
                Assert.Equal(2, prompt.ModeOptions!.Count);
                Assert.Empty(originalEntries);
                choice = prompt;
                snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
            }
            else if (snapshot is not null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                originalFingerprint ??= Fingerprint(live);
        };

        await table.RunAsync(_ => table.IsMain && spell.Zone == ZoneType.Hand ? LiveTable.Cast(spell) : null);
        Assert.Empty(table.Problems);
        Assert.NotNull(snapshot);
        Assert.NotNull(choice);
        Assert.NotNull(originalFingerprint);
        Assert.Equal(6, originalEntries.Count);

        for (var order = 0; order < 2; ++order)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await Restore(snapshot, prompts);
            var prompt = await Next(prompts);
            Assert.Equal(choice.PlayerId, prompt.PlayerId);
            Assert.Equal(choice.ModeOptions, prompt.ModeOptions);
            var replayEntries = Entries(replay);
            await replay.SubmitAsync(new ChooseModeCommand(order) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(prompts);
            Assert.Contains(nameof(ChooseScryCommand), prompt.ExpectedKinds);
            await replay.SubmitAsync(new ChooseScryCommand([], prompt.ScryView!.Select(card => card.InstanceId).ToArray())
                { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), (await Next(prompts)).ExpectedKinds);

            Assert.Equal(6 - order, replayEntries.Count);
            Assert.NotNull(Assert.Single(replayEntries.Select(move => move.Simultaneous).Distinct()));
            if (order == 0) Assert.Equal(originalEntries.Select(Receipt), replayEntries.Select(Receipt));
            Assert.Equal(order == 0, originalFingerprint == Fingerprint(replay));
        }

        using var departureIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var departurePrompts = Channel.CreateUnbounded<PromptDto>();
        using var departure = await Restore(snapshot, departurePrompts);
        var pending = await Next(departurePrompts);
        var departureEntries = Entries(departure);
        await departure.ConcedeAsync(pending.PlayerId).WaitAsync(HangGuard.Bound);
        Assert.True(departure.Alice.HasLost);
        Assert.Empty(departureEntries);
        Assert.Equal(6, originalEntries.Count);
        Assert.False(live.Alice.HasLost);
    }

    private static LiveTable Position()
    {
        var alice = new Seat(Hand: ["Gather the White Lotus"],
            Battlefield: ["Plains", "Plains", "Forest", "Forest", "Forest", "Parallel Lives", "Peregrin Took"]);
        var table = LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        table.Seed = Seed;
        table.KeepOpeningHands = true;
        return table;
    }

    private static async Task<GameFacade> Restore(GameSnapshot snapshot, Channel<PromptDto> prompts) =>
        await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts)
    {
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var newer)) prompt = newer;
        return prompt;
    }

    private static List<CardMovedEvent> Entries(GameFacade facade)
    {
        var entries = new List<CardMovedEvent>();
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.ArrivedCard is Permanent { IsToken: true }) entries.Add(move);
        });
        return entries;
    }

    private static (string Name, Guid Id) Receipt(CardMovedEvent move) => (move.ArrivedCard.Name, move.ArrivedCard.InstanceId);

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
}
